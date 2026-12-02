using CarRental.Shared.DTOs;

namespace CarRental.BookingService.Services;

// Kapsler de synkrone REST-kald til Car Service.
public interface ICarServiceClient
{
    Task<CarAvailabilityResponseDto?> CheckAvailabilityAsync(int carId, DateTime start, DateTime end);

    // Bilinfo til snapshot på bookingen. Null hvis bilen ikke kan hentes.
    Task<CarDetailsDto?> GetCarDetailsAsync(int carId);
    Task<bool> TryReserveAsync(int carId);

    // True hvis Car Service frigav bilen. False hvis Car Service ikke kunne nås eller svarede med fejl.
    Task<bool> ReleaseAsync(int carId);
}
