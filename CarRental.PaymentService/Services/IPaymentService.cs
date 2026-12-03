using CarRental.PaymentService.Models;

namespace CarRental.PaymentService.Services;

public interface IPaymentService
{
    // Krav: betaling online, fejlet betaling annullerer bookingen.
    // idempotencyKey: samme nøgle sendt igen giver den samme betaling tilbage.
    Task<Payment> ProcessPaymentAsync(int bookingId, decimal amount, string? idempotencyKey = null);

    Task<Payment?> GetByBookingIdAsync(int bookingId);

    // Saga-kompensation. Idempotent: refunderes samme booking to gange, sker der kun én refund.
    // Returnerer null hvis der ikke er en vellykket betaling at refundere.
    Task<Payment?> RefundAsync(int bookingId, decimal refundAmount);

    // Kaldes når booking.cancelled modtages. Uafhængig af rækkefølge og idempotent.
    Task HandleBookingCancelledAsync(int bookingId, decimal refundAmount);
}

// Samme Idempotency-Key er sendt med en anden booking eller et andet beløb.
// Det er en fejl hos klienten, så den afvises (422) og behandles ikke som en gentagelse.
public class IdempotencyKeyConflictException : Exception
{
    public IdempotencyKeyConflictException(string idempotencyKey)
        : base($"Idempotency-Key '{idempotencyKey}' has already been used for a different payment.")
    {
    }
}
