namespace CarRental.Shared.Events;

// Sendes af Payment Service når en betaling er refunderet (saga-kompensation).
public class PaymentRefundedEvent
{
    public int BookingId { get; set; }
    public int PaymentId { get; set; }
    public decimal RefundedAmount { get; set; }
}