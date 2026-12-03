namespace CarRental.Shared.Events;

// Sendes af Booking Service når en booking annulleres.
// Payment Service lytter og refunderer (saga-kompensation).
public class BookingCancelledEvent
{
    public int BookingId { get; set; }

    // Hvor meget kunden skal have tilbage. Ved annullering med gebyr er det
    // TotalPrice minus gebyret; ved gratis annullering hele beløbet.
    public decimal RefundAmount { get; set; }
}