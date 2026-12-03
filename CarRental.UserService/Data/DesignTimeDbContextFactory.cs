using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace CarRental.UserService.Data;

// Bruges KUN af "dotnet ef" (fx "dotnet ef migrations add ..."), så værktøjet kan lave
// en UserDbContext uden at starte hele servicen (RabbitMQ, testdata osv.).
// Når man laver en migration, behøver databasen ikke at køre.
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<UserDbContext>
{
    public UserDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("USERDB_CONNECTION")
            ?? "Host=localhost;Port=5433;Database=userdb;Username=carrental;Password=skift-mig";

        var options = new DbContextOptionsBuilder<UserDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new UserDbContext(options);
    }
}
