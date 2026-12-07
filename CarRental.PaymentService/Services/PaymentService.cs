using CarRental.PaymentService.Data;
using CarRental.PaymentService.Models;
using CarRental.Shared.Enums;
using CarRental.Shared.Events;
using Microsoft.EntityFrameworkCore;

namespace CarRental.PaymentService.Services;

// Gemmer betalinger i PostgreSQL via EF Core (PaymentDbContext).
public class PaymentService : IPaymentService
{
    private readonly PaymentDbContext _db;
    private readonly IPaymentEventPublisher _eventPublisher;

    public PaymentService(PaymentDbContext db, IPaymentEventPublisher eventPublisher)
    {
        _db = db;
        _eventPublisher = eventPublisher;
    }

    // Krav: betaling online. Idempotent på to niveauer:
    //  1. Idempotency-Key: samme request sendt igen -> samme svar, ingen ny betaling.
    //  2. BookingId: en booking kan aldrig have mere end én vellykket betaling.
    // Commutative: er bookingen allerede annulleret, afvises betalingen.
    public async Task<Payment> ProcessPaymentAsync(int bookingId, decimal amount, string? idempotencyKey = null)
    {
        idempotencyKey = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim();

        // 1. Har vi set denne request før? Samme nøgle skal også være samme booking og beløb.
        if (idempotencyKey is not null)
        {
            var sameRequest = await FindByIdempotencyKeyAsync(idempotencyKey);
            if (sameRequest is not null)
                return EnsureSameRequest(sameRequest, bookingId, amount, idempotencyKey);
        }

        // 2. Er bookingen allerede betalt (evt. med en anden nøgle)?
        var existing = await FindSucceededAsync(bookingId);
        if (existing is not null)
            return existing;

        // 3. Commutative: kom annulleringen FØR betalingen? Så må vi ikke trække penge.
        if (await IsCancelledAsync(bookingId))
        {
            var rejected = new Payment
            {
                BookingId = bookingId,
                Amount = amount,
                IdempotencyKey = idempotencyKey,
                Status = PaymentStatus.Failed,
                ProcessedAt = DateTime.UtcNow,
                FailureReason = "Booking is cancelled."
            };
            _db.Payments.Add(rejected);
            await _db.SaveChangesAsync();
            return rejected;
        }

        var payment = new Payment
        {
            BookingId = bookingId,
            Amount = amount,
            IdempotencyKey = idempotencyKey
        };

        // Simuleret gateway-kald — skift til rigtig udbyder (Stripe/PayPal) senere.
        var success = SimulateGatewayCall();

        payment.ProcessedAt = DateTime.UtcNow;
        payment.Status = success ? PaymentStatus.Succeeded : PaymentStatus.Failed;
        if (!success)
            payment.FailureReason = "Simulated gateway decline.";

        _db.Payments.Add(payment);
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // En samtidig request nåede først (samme Idempotency-Key eller allerede betalt
            // booking ramte et unikt index). Returnér den gemte betaling i stedet for en dublet.
            _db.Entry(payment).State = EntityState.Detached;

            var winner = (string.IsNullOrWhiteSpace(idempotencyKey) ? null : await FindByIdempotencyKeyAsync(idempotencyKey))
                         ?? await FindSucceededAsync(bookingId);

            return winner ?? throw new InvalidOperationException(
                $"Duplicate payment rejected for booking {bookingId}, but the existing payment was not found.");
        }

        // Resultatet sendes som event via RabbitMQ. Booking Service lytter og
        // bekræfter bookingen, eller annullerer den hvis betalingen fejlede.
        if (success)
            await _eventPublisher.PublishPaymentSucceededAsync(new PaymentSucceededEvent
            {
                BookingId = bookingId,
                PaymentId = payment.Id,
                Amount = amount
            });
        else
            await _eventPublisher.PublishPaymentFailedAsync(new PaymentFailedEvent
            {
                BookingId = bookingId,
                PaymentId = payment.Id,
                Reason = payment.FailureReason ?? "Payment failed."
            });

        // Commutative (race): annulleringen kan være kommet MENS vi betalte.
        // Så refunderes der med det samme, så slutresultatet er det samme som i trin 3.
        if (success)
        {
            var cancellation = await _db.CancelledBookings.AsNoTracking()
                .FirstOrDefaultAsync(c => c.BookingId == bookingId);
            if (cancellation is not null)
                return await RefundAsync(bookingId, cancellation.RefundAmount) ?? payment;
        }

        return payment;
    }

    public async Task<List<Payment>> GetLatestByBookingIdsAsync(IReadOnlyCollection<int> bookingIds)
    {
        if (bookingIds.Count == 0)
            return new List<Payment>();

        var ids = bookingIds.Distinct().ToArray();
        var payments = await _db.Payments.AsNoTracking()
            .Where(p => ids.Contains(p.BookingId))
            .ToListAsync();

        // Seneste betaling pr. booking (samme regel som GetByBookingIdAsync).
        return payments
            .GroupBy(p => p.BookingId)
            .Select(g => g.OrderByDescending(p => p.CreatedAt).First())
            .OrderBy(p => p.BookingId)
            .ToList();
    }

    public Task<Payment?> GetByBookingIdAsync(int bookingId)
    {
        return _db.Payments.AsNoTracking()
            .Where(p => p.BookingId == bookingId)
            .OrderByDescending(p => p.CreatedAt)
            .FirstOrDefaultAsync();
    }

    // Saga-kompensation: booking annulleret -> pengene tilbage.
    // Idempotent: kaldes den to gange for samme booking, sker der kun én refund.
    public async Task<Payment?> RefundAsync(int bookingId, decimal refundAmount)
    {
        var payment = await FindSucceededAsync(bookingId);
        if (payment is null)
        {
            // Allerede refunderet, eller aldrig betalt -> intet at gøre (idempotent).
            return await _db.Payments.AsNoTracking()
                .FirstOrDefaultAsync(p => p.BookingId == bookingId && p.Status == PaymentStatus.Refunded);
        }

        // Man kan aldrig få mere tilbage end man har betalt.
        var amount = Math.Clamp(refundAmount, 0m, payment.Amount);
        var now = DateTime.UtcNow;

        // Atomisk: kun den første af to samtidige refunds ændrer rækken (WHERE Status = Succeeded).
        var updated = await _db.Payments
            .Where(p => p.Id == payment.Id && p.Status == PaymentStatus.Succeeded)
            .ExecuteUpdateAsync(s => s
                .SetProperty(p => p.Status, PaymentStatus.Refunded)
                .SetProperty(p => p.RefundedAmount, amount)
                .SetProperty(p => p.RefundedAt, now));

        if (updated == 1)
        {
            // Simuleret gateway-refund. Med rigtig udbyder (Stripe) kaldes deres refund-API her.
            await _eventPublisher.PublishPaymentRefundedAsync(new PaymentRefundedEvent
            {
                BookingId = bookingId,
                PaymentId = payment.Id,
                RefundedAmount = amount
            });
        }

        return await _db.Payments.AsNoTracking().FirstAsync(p => p.Id == payment.Id);
    }

    // Kaldes når booking.cancelled modtages fra RabbitMQ.
    // Commutative: virker uanset om annulleringen kommer før eller efter betalingen.
    // Idempotent: samme besked to gange giver samme slutresultat.
    public async Task HandleBookingCancelledAsync(int bookingId, decimal refundAmount)
    {
        // 1. Husk annulleringen (kommer beskeden igen, findes den allerede).
        if (!await IsCancelledAsync(bookingId))
        {
            _db.CancelledBookings.Add(new CancelledBooking { BookingId = bookingId, RefundAmount = refundAmount });
            try
            {
                await _db.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                // Samme besked behandlet samtidig af en anden instans -> allerede gemt.
                _db.ChangeTracker.Clear();
            }
        }

        // 2. Er der en betaling, refunderes den. Er der ikke, afviser ProcessPaymentAsync den senere.
        await RefundAsync(bookingId, refundAmount);
    }

    // Samme nøgle brugt til en anden booking eller et andet beløb er en klientfejl, ikke en gentagelse.
    private static Payment EnsureSameRequest(Payment stored, int bookingId, decimal amount, string idempotencyKey)
    {
        if (stored.BookingId != bookingId || stored.Amount != amount)
            throw new IdempotencyKeyConflictException(idempotencyKey);

        return stored;
    }

    private Task<bool> IsCancelledAsync(int bookingId) =>
        _db.CancelledBookings.AnyAsync(c => c.BookingId == bookingId);

    private Task<Payment?> FindByIdempotencyKeyAsync(string idempotencyKey) =>
        _db.Payments.AsNoTracking()
            .FirstOrDefaultAsync(p => p.IdempotencyKey == idempotencyKey);

    private Task<Payment?> FindSucceededAsync(int bookingId) =>
        _db.Payments.AsNoTracking()
            .FirstOrDefaultAsync(p => p.BookingId == bookingId && p.Status == PaymentStatus.Succeeded);

    // Simuleret — lykkes altid for nu.
    private static bool SimulateGatewayCall() => true;
}