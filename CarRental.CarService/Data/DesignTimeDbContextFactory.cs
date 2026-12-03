using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace CarRental.CarService.Data;

// Bruges KUN af "dotnet ef" (fx "dotnet ef migrations add ..."), så værktøjet kan lave
// en CarDbContext uden at starte hele servicen (RabbitMQ, testdata osv.).
// Når man laver en migration, behøver databasen ikke at køre.
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<CarDbContext>
{
    public CarDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("CARDB_CONNECTION")
            ?? "Host=localhost;Port=5434;Database=cardb;Username=carrental;Password=skift-mig";

        var options = new DbContextOptionsBuilder<CarDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new CarDbContext(options);
    }
}
