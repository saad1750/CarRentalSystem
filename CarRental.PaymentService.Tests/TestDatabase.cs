using CarRental.PaymentService.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;

namespace CarRental.PaymentService.Tests;

// Én PostgreSQL-container (Testcontainers) til alle testklasser i projektet.
// En ny container nr. 2 i samme testkørsel gav timeouts på Windows/Docker Desktop, og én er også hurtigere.
// NUnit kører testklasserne én ad gangen. API-testene bruger egne booking-id'er (fra 1000),
// og refund-testene tømmer tabellerne før hver test. Kræver at Docker Desktop kører.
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

        // Længere timeouts: den første forbindelse til en ny container kan tage over 15 sekunder
        // på Windows/Docker Desktop (standard er 15).
        ConnectionString = new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString())
        {
            Timeout = 60,
            CommandTimeout = 120
        }.ConnectionString;

        await WaitUntilReadyAsync(ConnectionString);

        // Kører de rigtige migrations -> tester også at migrationerne virker.
        await using var db = NewContext();
        await db.Database.MigrateAsync();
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

    public static PaymentDbContext NewContext() =>
        new(new DbContextOptionsBuilder<PaymentDbContext>().UseNpgsql(ConnectionString).Options);
}
