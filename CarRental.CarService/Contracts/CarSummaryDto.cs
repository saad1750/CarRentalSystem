using CarRental.CarService.ReadModel;
using CarRental.Shared.Enums;

namespace CarRental.CarService.Contracts;

// REST-kontrakten for en bil i v1. Read-modellen (CarListing) er en intern detalje,
// så REST-klienter (fx Booking Service og systemtesten) beholder feltet "id" uanset
// hvordan read-modellen ser ud. GraphQL eksponerer read-modellen direkte (carId).
public record CarSummaryDto(
    int Id,
    string Make,
    string Model,
    string DisplayName,
    CarType Type,
    int PassengerCapacity,
    decimal PricePerDay,
    string Location,
    CarAvailabilityStatus Status)
{
    public static CarSummaryDto From(CarListing c) =>
        new(c.CarId, c.Make, c.Model, c.DisplayName, c.Type, c.PassengerCapacity, c.PricePerDay, c.Location, c.Status);
}
