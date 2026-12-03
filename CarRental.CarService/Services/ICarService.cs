using CarRental.CarService.Models;
using CarRental.Shared.DTOs;

namespace CarRental.CarService.Services;

// CQRS command-side: alt der ÆNDRER biler går gennem her og skriver til write-modellen
// (cars-tabellen). Efter hver ændring opdateres read-modellen (car_listings).
// Læsning/søgning ligger i ReadModel/CarQueryService, AI-anbefaling i Ai/CarRecommendationService.
public interface ICarService
{
    Task<Car> AddCarAsync(Car car);
    Task<Car?> UpdateCarAsync(Car car);

    // Tombstone: markerer bilen som slettet i stedet for at fjerne rækken.
    Task<bool> RemoveCarAsync(int carId);

    // Bruges af Booking Service før reservation. Læser write-modellen (ikke read-modellen),
    // fordi den skal være 100 % opdateret – read-modellen kan være et øjeblik bagud.
    Task<CarAvailabilityResponseDto> CheckAvailabilityAsync(CarAvailabilityRequestDto request);

    // Krav: først-til-mølle ved konkurrerende bookinger, aldrig double booking.
    // Sætter status til Reserved atomisk, kun hvis den stadig er Available.
    Task<bool> TryReserveAsync(int carId);

    Task ReleaseAsync(int carId);
}
