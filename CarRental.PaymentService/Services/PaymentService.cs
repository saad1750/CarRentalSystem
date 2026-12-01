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
    public async Task<Payment> ProcessPaymentAsync(int bookingId, decimal amount, string? idempotencyKey = null)
    {
        // 1. Har vi set denne request før?
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            var sameRequest = await FindByIdempotencyKeyAsync(idempotencyKey);
            if (sameRequest is not null)
                return sameRequest;
        }

        // 2. Er bookingen allerede betalt (evt. med en anden nøgle)?
        var existing = await FindSucceededAsync(bookingId);
        if (existing is not null)
            return existing;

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

        return payment;
    }

    public Task<Payment> ProcessPaymentAsync(int bookingId, decimal amount)
    {
        throw new NotImplementedException();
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

    private Task<Payment?> FindSucceededAsync(int bookingId) =>
        _db.Payments.AsNoTracking()
            .FirstOrDefaultAsync(p => p.BookingId == bookingId && p.Status == PaymentStatus.Succeeded);

    // Simuleret — lykkes altid for nu.
    private static bool SimulateGatewayCall() => true;
}