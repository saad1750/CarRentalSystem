using CarRental.Shared.Enums;

namespace CarRental.CarService.ReadModel;

// CQRS read-model: én flad række pr. (ikke-slettet) bil, optimeret til søgning.
// Skrives KUN af CarListingProjector – aldrig direkte af API'et.
// Kan altid genopbygges fra write-modellen (cars-tabellen), se CarListingProjector.RebuildAsync.
public class CarListing
{
    public int CarId { get; set; }

    // Forudberegnet til visning, så frontenden ikke selv skal sætte "Make Model" sammen.
    public string DisplayName { get; set; } = string.Empty;

    public string Make { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public CarType Type { get; set; }
    public int PassengerCapacity { get; set; }
    public decimal PricePerDay { get; set; }
    public string Location { get; set; } = string.Empty;
    public CarAvailabilityStatus Status { get; set; }

    // Forudberegnet (Status == Available), så søgningen filtrerer på en indekseret bool.
    public bool IsAvailable { get; set; }

    // Hvornår projektionen sidst blev opdateret – nyttigt til fejlsøgning af eventual consistency.
    public DateTime ProjectedAt { get; set; }
}
