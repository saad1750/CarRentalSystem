using CarRental.PaymentService.Models;

namespace CarRental.PaymentService.Services;

public interface IPaymentService
{
    // Krav: betaling online, fejlet betaling annullerer bookingen.
    Task<Payment> ProcessPaymentAsync(int bookingId, decimal amount, string? idempotencyKey);

    Task<Payment?> GetByBookingIdAsync(int bookingId);
    
    // Saga-kompensation. Idempotent: refunderes samme booking to gange, sker der kun én refund.
// Returnerer null hvis der ikke er en vellykket betaling at refundere.
    Task<Payment?> RefundAsync(int bookingId, decimal refundAmount);
}
