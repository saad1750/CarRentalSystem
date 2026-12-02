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
    //  1. Idempotency-Key: samme request sendt igen (dobbeltklik, retry efter timeout)
    //     giver den samme betaling tilbage, uden ny betaling og uden nyt event.
    //  2. BookingId: en booking kan aldrig have mere end én vellykket betaling,
    //     heller ikke hvis klienten sender en ny nøgle.
    public async Task<Payment> ProcessPaymentAsync(int bookingId, decimal amount, string? idempotencyKey = null)
    {
        var key = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim();

        // 1. Har vi set denne request før?
        if (key is not null)
        {
            var sameRequest = await FindByIdempotencyKeyAsync(key);
            if (sameRequest is not null)
                return EnsureSameRequest(sameRequest, bookingId, amount, key);
        }

        // 2. Er bookingen allerede betalt?
        var existing = await FindSucceededAsync(bookingId);
        if (existing is not null)
            return existing;

        var payment = new Payment
        {
            BookingId = bookingId,
            Amount = amount,
            IdempotencyKey = key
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
            // En samtidig request nåede først og ramte et unikt index: samme Idempotency-Key,
            // eller en vellykket betaling for samme booking. Returnér den gemte betaling i
            // stedet for at lave en dublet. Der sendes ikke et event mere.
            _db.Entry(payment).State = EntityState.Detached;

            if (key is not null && await FindByIdempotencyKeyAsync(key) is { } sameRequest)
                return EnsureSameRequest(sameRequest, bookingId, amount, key);

            if (await FindSucceededAsync(bookingId) is { } alreadyPaid)
                return alreadyPaid;

            throw;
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

        return payment;
    }

    public Task<Payment?> GetByBookingIdAsync(int bookingId)
    {
        return _db.Payments.AsNoTracking()
            .Where(p => p.BookingId == bookingId)
            .OrderByDescending(p => p.CreatedAt)
            .FirstOrDefaultAsync();
    }

    private Task<Payment?> FindByIdempotencyKeyAsync(string idempotencyKey) =>
        _db.Payments.AsNoTracking()
            .FirstOrDefaultAsync(p => p.IdempotencyKey == idempotencyKey);

    // Samme nøgle må kun bruges til den samme betaling. Er booking eller beløb
    // anderledes, er det ikke en gentagelse, men en fejl hos klienten.
    private static Payment EnsureSameRequest(Payment stored, int bookingId, decimal amount, string idempotencyKey)
    {
        if (stored.BookingId != bookingId || stored.Amount != amount)
            throw new IdempotencyKeyConflictException(idempotencyKey);

        return stored;
    }

    private Task<Payment?> FindSucceededAsync(int bookingId) =>
        _db.Payments.AsNoTracking()
            .FirstOrDefaultAsync(p => p.BookingId == bookingId && p.Status == PaymentStatus.Succeeded);

    // Simuleret — lykkes altid for nu.
    private static bool SimulateGatewayCall() => true;
}
