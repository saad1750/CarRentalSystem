using CarRental.Shared.Enums;

namespace CarRental.BookingService.Services;

// Booking Service' egen udgave af en bil fra Car Service. Den indeholder kun de
// felter, Booking skal bruge til snapshot på bookingen, og ligger her i Booking
// Service i stedet for i CarRental.Shared, så Car Service ikke skal ændres.
public class CarDetailsDto
{
    public int Id { get; set; }
    public string Make { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public CarType Type { get; set; }
    public string Location { get; set; } = string.Empty;
}
