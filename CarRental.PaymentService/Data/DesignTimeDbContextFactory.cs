using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace CarRental.PaymentService.Data;

// Bruges KUN af "dotnet ef" (fx "dotnet ef migrations add ..."), så værktøjet kan lave
// en PaymentDbContext uden at starte hele servicen (RabbitMQ, testdata osv.).
// Når man laver en migration, behøver databasen ikke at køre.
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<PaymentDbContext>
{
    public PaymentDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("PAYMENTDB_CONNECTION")
            ?? "Host=localhost;Port=5436;Database=paymentdb;Username=carrental;Password=skift-mig";

        var options = new DbContextOptionsBuilder<PaymentDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new PaymentDbContext(options);
    }
}
