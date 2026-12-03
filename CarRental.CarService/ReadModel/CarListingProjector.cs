using CarRental.CarService.Data;
using CarRental.Shared.Enums;
using Microsoft.EntityFrameworkCore;

namespace CarRental.CarService.ReadModel;

// Holder read-modellen (car_listings) i sync med write-modellen (cars).
//
// Projektionen læser ALTID bilens nuværende tilstand fra cars-tabellen i stedet for
// at anvende en "ændring". Derfor er den:
//  - idempotent: at projicere samme bil to gange giver samme resultat
//  - rækkefølge-uafhængig: kører to projektioner i "forkert" rækkefølge, vinder
//    stadig den nyeste tilstand, fordi begge læser den aktuelle række.
public static class CarListingProjector
{
    public static async Task ProjectAsync(CarDbContext db, int carId, CancellationToken ct = default)
    {
        // IgnoreQueryFilters: vi skal også se soft-deleted biler for at kunne fjerne dem.
        var car = await db.Cars.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == carId, ct);

        if (car is null || car.IsDeleted)
        {
            // Tombstone i write-modellen => bilen forsvinder fra read-modellen.
            await db.CarListings.Where(l => l.CarId == carId).ExecuteDeleteAsync(ct);
            return;
        }

        var displayName = $"{car.Make} {car.Model}";
        var type = car.Type.ToString();
        var status = car.Status.ToString();
        var isAvailable = car.Status == CarAvailabilityStatus.Available;
        var now = DateTime.UtcNow;

        // Atomisk upsert i PostgreSQL – ingen race mellem "findes den?" og INSERT.
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO car_listings
                ("CarId", "DisplayName", "Make", "Model", "Type", "PassengerCapacity",
                 "PricePerDay", "Location", "Status", "IsAvailable", "ProjectedAt")
            VALUES
                ({car.Id}, {displayName}, {car.Make}, {car.Model}, {type}, {car.PassengerCapacity},
                 {car.PricePerDay}, {car.Location}, {status}, {isAvailable}, {now})
            ON CONFLICT ("CarId") DO UPDATE SET
                "DisplayName" = EXCLUDED."DisplayName",
                "Make" = EXCLUDED."Make",
                "Model" = EXCLUDED."Model",
                "Type" = EXCLUDED."Type",
                "PassengerCapacity" = EXCLUDED."PassengerCapacity",
                "PricePerDay" = EXCLUDED."PricePerDay",
                "Location" = EXCLUDED."Location",
                "Status" = EXCLUDED."Status",
                "IsAvailable" = EXCLUDED."IsAvailable",
                "ProjectedAt" = EXCLUDED."ProjectedAt"
            """, ct);
    }

    // Genopbygger hele read-modellen fra write-modellen. Køres ved opstart, så en
    // projektion der fejlede (fx et crash mellem write og projektion) bliver rettet.
    public static async Task RebuildAsync(CarDbContext db, CancellationToken ct = default)
    {
        var ids = await db.Cars.IgnoreQueryFilters().Select(c => c.Id).ToListAsync(ct);

        await db.CarListings.Where(l => !ids.Contains(l.CarId)).ExecuteDeleteAsync(ct);

        foreach (var id in ids)
            await ProjectAsync(db, id, ct);
    }
}
