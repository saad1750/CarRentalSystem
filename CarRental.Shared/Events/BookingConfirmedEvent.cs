namespace CarRental.Shared.Events;

// Krav: bekræftelse sendes (email/SMS), og fejlet afsendelse må ikke
// annullere bookingen (der prøves igen i stedet).
// Sendes fra Booking Service til Notification Service via message queue,
// så en langsom/fejlende Notification Service aldrig kan blokere en booking.
public class BookingConfirmedEvent
{
    public int BookingId { get; set; }
    public int CustomerId { get; set; }

    // Kundens navn og e-mail. Booking Service henter dem fra User Service, når bookingen bekræftes.
    // (Tilføjet i 2.1.0: CustomerName, CarMake, CarModel, PickupLocation. Nye felter med standardværdier,
    // så ældre afsendere og modtagere stadig virker – derfor kun en minor-version.)
    public string CustomerEmail { get; set; } = string.Empty;
    public string CustomerName { get; set; } = string.Empty;

    public int CarId { get; set; }
    public string CarMake { get; set; } = string.Empty;
    public string CarModel { get; set; } = string.Empty;
    public string PickupLocation { get; set; } = string.Empty;
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public decimal TotalPrice { get; set; }
}
