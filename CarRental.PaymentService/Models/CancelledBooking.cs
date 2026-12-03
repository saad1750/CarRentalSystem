namespace CarRental.PaymentService.Models;

// Husker at en booking er annulleret, så rækkefølgen af beskeder ikke betyder noget
// (commutative handler): kommer annulleringen FØR betalingen, afvises betalingen.
public class CancelledBooking
{
    public int BookingId { get; set; }
    public decimal RefundAmount { get; set; }
    public DateTime CancelledAt { get; set; } = DateTime.UtcNow;
}