using CarRental.CarService.Models;
using CarRental.Shared.DTOs;
using CarRental.Shared.Enums;

namespace CarRental.CarService.Services;

// CQRS command-side: alt der ÆNDRER biler går gennem her og skriver til write-modellen
// (cars-tabellen). Efter hver ændring opdateres read-modellen (car_listings).
// Læsning/søgning ligger i ReadModel/CarQueryService, AI-anbefaling i Ai/CarRecommendationService.
public interface ICarService
{
    Task<Car> AddCarAsync(Car car);
    Task<Car?> UpdateCarAsync(Car car);

    // Krav (personale): opdatér bilens driftsstatus, fx "på værksted" efter en skade ved aflevering.
    // null = bilen findes ikke.
    Task<Car?> SetStatusAsync(int carId, CarAvailabilityStatus status);

    // Tombstone: markerer bilen som slettet i stedet for at fjerne rækken.
    Task<bool> RemoveCarAsync(int carId);

    // Bruges af Booking Service før reservation. Læser write-modellen (ikke read-modellen),
    // fordi den skal være 100 % opdateret. Ledig = bilen er i drift og har ingen
    // reservation, der overlapper perioden.
    Task<CarAvailabilityResponseDto> CheckAvailabilityAsync(CarAvailabilityRequestDto request);

    // Krav: først-til-mølle ved konkurrerende bookinger, aldrig double booking.
    // Reserverer bilen i perioden, kun hvis ingen anden reservation overlapper (atomisk).
    Task<bool> TryReserveAsync(int carId, DateTime startDate, DateTime endDate);

    // Fjerner reservationen for perioden (annullering, fejlet betaling eller aflevering).
    Task ReleaseAsync(int carId, DateTime startDate, DateTime endDate);
}
