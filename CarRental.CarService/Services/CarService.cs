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

    // Kun status ændres; resten af bilen (pris, model ...) kan kun admin rette via UpdateCarAsync.
    public async Task<Car?> SetStatusAsync(int carId, CarAvailabilityStatus status)
    {
        var car = await _db.Cars.FirstOrDefaultAsync(c => c.Id == carId);
        if (car is null)
            return null;

        if (car.Status != status)
        {
            car.Status = status;
            await _db.SaveChangesAsync();
            await CarListingProjector.ProjectAsync(_db, carId); // read-modellen: på værksted = ikke søgbar
        }

        return car;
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

    // Krav: realtidstjek af tilgængelighed for en periode.
    // Uden periode (StartDate/EndDate ikke sat) tjekkes kun, at bilen findes og er i drift.
    public async Task<CarAvailabilityResponseDto> CheckAvailabilityAsync(CarAvailabilityRequestDto request)
    {
        var car = await _db.Cars.AsNoTracking().FirstOrDefaultAsync(c => c.Id == request.CarId);
        var available = car is not null && car.Status == CarAvailabilityStatus.Available;

        if (available && HasPeriod(request.StartDate, request.EndDate))
        {
            var (start, end) = (ToUtc(request.StartDate), ToUtc(request.EndDate));
            available = !await OverlapsAsync(request.CarId, start, end);
        }

        return new CarAvailabilityResponseDto
        {
            CarId = request.CarId,
            IsAvailable = available,
            PricePerDay = car?.PricePerDay ?? 0m
        };
    }

    // Krav: først-til-mølle, aldrig double booking.
    // Tjek og indsættelse sker i én transaktion med en PostgreSQL advisory lock pr. bil:
    // kommer to bookinger af samme bil samtidig, venter den ene på den anden og ser
    // derefter den første reservation. Låsen ligger i databasen, så det virker også
    // med flere instanser af Car Service. Forskellige biler låser ikke hinanden.
    public async Task<bool> TryReserveAsync(int carId, DateTime startDate, DateTime endDate)
    {
        var (start, end) = (ToUtc(startDate), ToUtc(endDate));
        if (end <= start)
            return false;

        // Databasen er sat op med automatiske genforsøg (EnableRetryOnFailure i Program.cs).
        // En transaktion skal så køres gennem "execution strategy", så hele blokken
        // (lås, tjek og indsæt) prøves igen samlet, hvis forbindelsen svigter.
        var strategy = _db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            _db.ChangeTracker.Clear(); // et tidligere, fejlet forsøg må ikke efterlade en reservation

            await using var transaction = await _db.Database.BeginTransactionAsync();
            await _db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({(long)carId})");

            var car = await _db.Cars.AsNoTracking().FirstOrDefaultAsync(c => c.Id == carId);
            if (car is null || car.Status != CarAvailabilityStatus.Available)
                return false; // slettet, ukendt eller på værksted (transaktionen rulles tilbage)

            if (await OverlapsAsync(carId, start, end))
                return false;

            _db.CarReservations.Add(new CarReservation { CarId = carId, StartDate = start, EndDate = end });
            await _db.SaveChangesAsync();
            await transaction.CommitAsync(); // låsen slippes her
            return true;
        });
    }

    // Kaldes af Booking Service ved annullering, fejlet betaling eller aflevering.
    // Fjerner reservationen, der overlapper perioden (der kan højst være én pr. bil og periode).
    // Idempotent: findes reservationen ikke (længere), sker der ingenting.
    public async Task ReleaseAsync(int carId, DateTime startDate, DateTime endDate)
    {
        var (start, end) = (ToUtc(startDate), ToUtc(endDate));
        await _db.CarReservations
            .Where(r => r.CarId == carId && r.StartDate < end && r.EndDate > start)
            .ExecuteDeleteAsync();
    }

    private Task<bool> OverlapsAsync(int carId, DateTime start, DateTime end) =>
        _db.CarReservations.AnyAsync(r => r.CarId == carId && r.StartDate < end && r.EndDate > start);

    private static bool HasPeriod(DateTime start, DateTime end) =>
        start != default && end != default && end > start;

    // PostgreSQL (timestamptz) kræver UTC. Datoer uden tidszone opfattes som UTC.
    internal static DateTime ToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
