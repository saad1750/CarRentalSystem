namespace CarRental.BookingService.Models;

// Husker hvilken booking en Idempotency-Key har oprettet.
// Sender klienten samme POST igen med samme nøgle (fx fordi svaret blev væk på
// nettet, eller kunden klikkede to gange), får den den samme booking tilbage i
// stedet for at der oprettes en ny.
public class IdempotencyRecord
{
    // Nøglen fra headeren "Idempotency-Key", typisk et GUID lavet af klienten.
    public string Key { get; set; } = string.Empty;

    // SHA-256 af request-indholdet. Bruges til at opdage, hvis samme nøgle
    // genbruges til en anden booking.
    public string RequestHash { get; set; } = string.Empty;

    public int BookingId { get; set; }
    public Booking? Booking { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
