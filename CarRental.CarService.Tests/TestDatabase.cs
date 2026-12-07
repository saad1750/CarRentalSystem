using CarRental.CarService.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;

namespace CarRental.CarService.Tests;

// Én PostgreSQL-container (Testcontainers) til alle testklasser i projektet.
// To containere efter hinanden gav timeouts på Windows/Docker Desktop, og én er også hurtigere.
// NUnit kører testklasserne én ad gangen, så de deler databasen uden at forstyrre hinanden:
// hver klasse tømmer selv tabellerne, før den bruger dem. Kræver at Docker Desktop kører.
[SetUpFixture]
public class TestDatabase
{
    private static PostgreSqlContainer? _postgres;

    public static string ConnectionString { get; private set; } = null!;

    [OneTimeSetUp]
    public async Task StartAsync()
    {
        _postgres = new PostgreSqlBuilder().WithImage("postgres:16-alpine").Build();
        await _postgres.StartAsync();

        // Containerens egen database. CREATE DATABASE gav timeouts på Windows.
        // Længere timeouts, fordi den første forbindelse til en ny container kan være langsom.
        ConnectionString = new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString())
        {
            Timeout = 60,
            CommandTimeout = 120
        }.ConnectionString;

        await WaitUntilReadyAsync(ConnectionString);

        await using var db = NewContext();
        await db.Database.EnsureCreatedAsync();
    }

    // Venter, til PostgreSQL faktisk svarer på en forbindelse udefra.
    // Postgres-imaget genstarter serveren én gang under opstart; en forbindelse, der rammer
    // genstarten, kan hænge på Windows/Docker Desktop. Derfor korte forsøg, gentaget.
    private static async Task WaitUntilReadyAsync(string baseConnectionString)
    {
        var probe = new NpgsqlConnectionStringBuilder(baseConnectionString) { Timeout = 10, Pooling = false }.ConnectionString;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var connection = new NpgsqlConnection(probe);
                await connection.OpenAsync();
                await using var command = new NpgsqlCommand("SELECT 1", connection) { CommandTimeout = 10 };
                await command.ExecuteScalarAsync();
                return;
            }
            catch (Exception ex) when ((ex is NpgsqlException or TimeoutException) && attempt < 12)
            {
                await Task.Delay(TimeSpan.FromSeconds(2));
            }
        }
    }

    [OneTimeTearDown]
    public async Task StopAsync()
    {
        if (_postgres is not null)
            await _postgres.DisposeAsync();
    }

    // Samme opsætning som i Program.cs (med automatiske genforsøg).
    public static CarDbContext NewContext() =>
        new(new DbContextOptionsBuilder<CarDbContext>()
            .UseNpgsql(ConnectionString, npgsql => npgsql.EnableRetryOnFailure())
            .Options);

    // Tomme tabeller og id'er fra 1.
    public static async Task ClearAsync()
    {
        await using var db = NewContext();
        await db.Database.ExecuteSqlRawAsync("TRUNCATE TABLE car_reservations, car_listings, cars RESTART IDENTITY");
    }
}
