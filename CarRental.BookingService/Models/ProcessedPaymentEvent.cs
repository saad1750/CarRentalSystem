namespace CarRental.BookingService.Models;

// Et betalings-event, Booking Service allerede har behandlet.
// RabbitMQ leverer "mindst én gang", så samme event kan komme igen.
// Findes (PaymentId, EventType) her, springes eventet over.
public class ProcessedPaymentEvent
{
    public int PaymentId { get; set; }

    // "payment.succeeded" eller "payment.failed".
    public string EventType { get; set; } = string.Empty;

    public int BookingId { get; set; }
    public DateTime ProcessedAt { get; set; } = DateTime.UtcNow;
}
