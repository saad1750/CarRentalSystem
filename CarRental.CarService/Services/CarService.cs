using CarRental.CarService.Data;
using CarRental.CarService.Models;
using CarRental.CarService.ReadModel;
using CarRental.Shared.DTOs;
using CarRental.Shared.Enums;
using Microsoft.EntityFrameworkCore;

namespace CarRental.CarService.Services;

// CQRS command-side: skriver til write-modellen (cars) og opdaterer derefter
// read-modellen (car_listings) via CarListingProjector.
public class CarService : ICarService
{
    private readonly CarDbContext _db;

    public CarService(CarDbContext db)
    {
        _db = db;
    }

    // Krav: admin kan tilføje/opdatere/fjerne biler.
    public async Task<Car> AddCarAsync(Car car)
    {
        car.Id = 0; // databasen tildeler næste ledige id
        car.IsDeleted = false; // en ny bil kan ikke oprettes som tombstone
        car.DeletedAt = null;

        _db.Cars.Add(car);
        await _db.SaveChangesAsync();
        await CarListingProjector.ProjectAsync(_db, car.Id);
        return car;
    }

    public async Task<Car?> UpdateCarAsync(Car car)
    {
        var existing = await _db.Cars.FirstOrDefaultAsync(c => c.Id == car.Id);
        if (existing is null)
            return null;

        // Kopiér felterne over på den indlæste bil. Så bruger concurrency-tjekket
        // databasens version og ikke det, klienten sendte.
        existing.Make = car.Make;
        existing.Model = car.Model;
        existing.Type = car.Type;
        existing.PassengerCapacity = car.PassengerCapacity;
        existing.PricePerDay = car.PricePerDay;
        existing.Location = car.Location;
        existing.Status = car.Status;

        await _db.SaveChangesAsync(); // DbUpdateConcurrencyException hvis bilen er ændret imens
        await CarListingProjector.ProjectAsync(_db, existing.Id);
        return existing;
    }

    // Tombstone pattern: rækken slettes ikke, den markeres som slettet.
    // Gamle bookinger peger stadig på et gyldigt bil-id, og admin kan se hvad der er fjernet.
    // Query filteret (!IsDeleted) gør, at en allerede slettet bil ikke rammes igen,
    // så et gentaget DELETE returnerer false (404) uden at ændre noget (idempotent).
    public async Task<bool> RemoveCarAsync(int carId)
    {
        var now = DateTime.UtcNow;
        var deleted = await _db.Cars
            .Where(c => c.Id == carId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.IsDeleted, true)
                .SetProperty(c => c.DeletedAt, now));

        if (deleted > 0)
            await CarListingProjector.ProjectAsync(_db, carId); // fjerner bilen fra read-modellen

        return deleted > 0;
    }

    // Krav: realtidstjek af tilgængelighed.
    public async Task<CarAvailabilityResponseDto> CheckAvailabilityAsync(CarAvailabilityRequestDto request)
    {
        var car = await _db.Cars.AsNoTracking().FirstOrDefaultAsync(c => c.Id == request.CarId);

        return new CarAvailabilityResponseDto
        {
            CarId = request.CarId,
            IsAvailable = car is not null && car.Status == CarAvailabilityStatus.Available,
            PricePerDay = car?.PricePerDay ?? 0m
        };
    }

    // Krav: først-til-mølle, aldrig double booking.
    // Én atomisk UPDATE ... WHERE Status = 'Available' i databasen: kun den første
    // af to samtidige forespørgsler ændrer rækken, den anden rammer 0 rækker.
    // Virker også når der kører flere instanser af Car Service.
    public async Task<bool> TryReserveAsync(int carId)
    {
        var updated = await _db.Cars
            .Where(c => c.Id == carId && c.Status == CarAvailabilityStatus.Available)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, CarAvailabilityStatus.Reserved));

        if (updated == 1)
            await CarListingProjector.ProjectAsync(_db, carId);

        return updated == 1;
    }

    // Kaldes af Booking Service ved annullering, fejlet betaling eller aflevering.
    // Biler på værksted røres ikke.
    public async Task ReleaseAsync(int carId)
    {
        var updated = await _db.Cars
            .Where(c => c.Id == carId && c.Status != CarAvailabilityStatus.InMaintenance)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, CarAvailabilityStatus.Available));

        if (updated > 0)
            await CarListingProjector.ProjectAsync(_db, carId);
    }
}
