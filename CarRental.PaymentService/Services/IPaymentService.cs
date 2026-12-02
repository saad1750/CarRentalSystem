using CarRental.PaymentService.Models;

namespace CarRental.PaymentService.Services;

public interface IPaymentService
{
    // Krav: betaling online, fejlet betaling annullerer bookingen.
    // Idempotent: samme idempotencyKey eller samme booking giver aldrig en ny betaling.
    // Kaster IdempotencyKeyConflictException, hvis nøglen allerede er brugt til en anden betaling.
    Task<Payment> ProcessPaymentAsync(int bookingId, decimal amount, string? idempotencyKey = null);

    Task<Payment?> GetByBookingIdAsync(int bookingId);
}

// Samme Idempotency-Key er sendt med en anden booking eller et andet beløb.
// Det er en fejl hos klienten, så den skal afvises og ikke behandles som en gentagelse.
public class IdempotencyKeyConflictException : Exception
{
    public IdempotencyKeyConflictException(string idempotencyKey)
        : base($"Idempotency-Key '{idempotencyKey}' has already been used for a different payment.")
    {
    }
}
