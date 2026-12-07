using CarRental.CarService.Models;
using CarRental.Shared.Enums;
using Microsoft.EntityFrameworkCore;

namespace CarRental.CarService.Data;

// Testdata: flåden på den ene udlejningslokation (København), id 1-27, alle fem biltyper.
// Id 1-10 er den oprindelige flåde. Status passer til bookingerne i Booking Service'
// testdata (udlejet/reserveret). Id 11-27 er tilføjet: flere mærker og eksklusive biler (Audi, BMW, Mercedes, Porsche, Mustang).
public static class CarSeedData
{
    private const string Location = "København";

    public static async Task SeedAsync(CarDbContext db)
    {
        // Kun biler, hvis id ikke findes endnu, tilføjes. Så får en eksisterende database
        // også de nye biler ved næste opstart, uden at noget bliver overskrevet.
        // IgnoreQueryFilters: også soft-deleted biler tæller, så et slettet id ikke genopstår.
        var existingIds = await db.Cars.IgnoreQueryFilters().Select(c => c.Id).ToListAsync();
        var missing = Fleet().Where(c => !existingIds.Contains(c.Id)).ToList();
        if (missing.Count == 0)
            return;

        db.Cars.AddRange(missing);
        await db.SaveChangesAsync();
        await db.ResetIdSequenceAsync("cars");
    }

    private static IEnumerable<Car> Fleet() => new[]
    {
        // Oprindelig flåde
        Car(1, "Peugeot", "208", CarType.Economy, 5, 279m),
        Car(2, "Fiat", "500", CarType.Economy, 4, 249m),
        Car(3, "Toyota", "Corolla", CarType.Compact, 5, 379m, CarAvailabilityStatus.RentedOut),  // booking 5 er afhentet
        Car(4, "Hyundai", "i30", CarType.Compact, 5, 359m, CarAvailabilityStatus.Reserved),       // booking 7 er bekræftet
        Car(5, "Audi", "Q5", CarType.SUV, 5, 749m, CarAvailabilityStatus.Reserved),               // booking 8 er bekræftet
        Car(6, "Mercedes-Benz", "GLC", CarType.SUV, 5, 949m),
        Car(7, "BMW", "5 Series", CarType.Luxury, 5, 1099m),
        Car(8, "Polestar", "2", CarType.Luxury, 5, 949m, CarAvailabilityStatus.InMaintenance),    // på værksted
        Car(9, "Mercedes-Benz", "Vito Tourer", CarType.Van, 8, 849m),
        Car(10, "Volkswagen", "Caravelle", CarType.Van, 9, 899m),

        // Economy og compact
        Car(11, "Kia", "Picanto", CarType.Economy, 4, 229m),
        Car(12, "Volkswagen", "Polo", CarType.Economy, 5, 269m),
        Car(13, "Audi", "A3 Sportback", CarType.Compact, 5, 479m),
        Car(14, "BMW", "1 Series", CarType.Compact, 5, 489m),
        Car(15, "Mercedes-Benz", "A-Class", CarType.Compact, 5, 499m),

        // SUV
        Car(16, "Mercedes-Benz", "GLE", CarType.SUV, 5, 1149m),
        Car(17, "BMW", "X5", CarType.SUV, 5, 1249m),
        Car(18, "Audi", "Q7", CarType.SUV, 7, 1299m),               // 7 sæder
        Car(19, "Porsche", "Cayenne", CarType.SUV, 5, 1899m),
        Car(20, "Mercedes-AMG", "G 63", CarType.SUV, 5, 3499m),

        // Luksus og sportsvogne
        Car(21, "Ford", "Mustang GT", CarType.Luxury, 4, 1499m),
        Car(22, "Mercedes-Benz", "S-Class", CarType.Luxury, 5, 2199m),
        Car(23, "BMW", "M4 Competition", CarType.Luxury, 4, 2299m),
        Car(24, "Audi", "RS6 Avant", CarType.Luxury, 5, 2399m),
        Car(25, "Porsche", "Taycan", CarType.Luxury, 4, 2599m),     // el-bil
        Car(26, "Porsche", "911 Carrera", CarType.Luxury, 4, 2999m),

        // Minibus
        Car(27, "Mercedes-Benz", "V-Class", CarType.Van, 7, 1299m)
    };

    private static Car Car(int id, string make, string model, CarType type, int passengers, decimal price,
        CarAvailabilityStatus status = CarAvailabilityStatus.Available) => new()
    {
        Id = id, Make = make, Model = model, Type = type, PassengerCapacity = passengers,
        PricePerDay = price, Location = Location, Status = status
    };
}
