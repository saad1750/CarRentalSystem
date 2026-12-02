using CarRental.Shared.Enums;

namespace CarRental.PaymentService.Models;

public class Payment
{
    public int Id { get; set; }
    public int BookingId { get; set; }
    public decimal Amount { get; set; }
    public PaymentStatus Status { get; set; } = PaymentStatus.Pending;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ProcessedAt { get; set; }

    // Sættes kun ved Failed.
    public string? FailureReason { get; set; }

    // Krav: idempotente operationer. Sendes af klienten i headeren "Idempotency-Key"
    // (fx en GUID pr. betalingsforsøg). Samme nøgle sendt igen = samme betaling, ingen ny.
    public string? IdempotencyKey { get; set; }
}
