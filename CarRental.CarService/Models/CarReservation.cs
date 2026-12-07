namespace CarRental.CarService.Models;

// En reservation af en bil i en periode (en "kalender" pr. bil).
// Oprettes af Booking Service, når en booking laves, og fjernes ved annullering,
// fejlet betaling eller aflevering. En bil kan have mange reservationer, så længe
// perioderne ikke overlapper. Derfor kan en bil, der er booket i februar, stadig
// bookes i marts.
public class CarReservation
{
    public int Id { get; set; }
    public int CarId { get; set; }

    // [StartDate, EndDate): starten er med, slutningen ikke. To bookinger hvor den ene
    // slutter kl. 10, og den næste starter kl. 10 samme dag, overlapper derfor ikke.
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
