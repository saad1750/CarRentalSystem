using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace CarRental.BookingService.Data;

// Bruges KUN af "dotnet ef" (fx "dotnet ef migrations add ..."), så værktøjet kan lave
// en BookingDbContext uden at starte hele servicen (RabbitMQ, testdata osv.).
// Når man laver en migration, behøver databasen ikke at køre.
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<BookingDbContext>
{
    public BookingDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("BOOKINGDB_CONNECTION")
            ?? "Host=localhost;Port=5435;Database=bookingdb;Username=carrental;Password=skift-mig";

        var options = new DbContextOptionsBuilder<BookingDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new BookingDbContext(options);
    }
}
