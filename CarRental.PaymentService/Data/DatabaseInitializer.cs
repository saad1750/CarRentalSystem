using Microsoft.EntityFrameworkCore;

namespace CarRental.PaymentService.Data;

// Køres én gang ved opstart (se Program.cs):
//  1. venter på at databasen er klar (Postgres-containeren kan være lidt længere om at starte)
//  2. kører de EF Core-migrations i Migrations/, som databasen ikke har fået endnu
//  3. indsætter testdata, hvis "Database:SeedTestData" er true og tabellerne er tomme
//
// Krav: databaseversionering med et migrationsværktøj. Ændres modellen, laves en ny
// migration med: dotnet ef migrations add <Navn> --project CarRental.PaymentService
// Databasen opdateres så automatisk ved næste opstart – der skal ikke nulstilles.
public static class DatabaseInitializer
{
    private const int MaxAttempts = 10;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(3);

    public static async Task InitializeDatabaseAsync<TContext>(
        this WebApplication app,
        Func<TContext, Task> seed)
        where TContext : DbContext
    {
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(DatabaseInitializer));
        var seedTestData = app.Configuration.GetValue("Database:SeedTestData", false);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var scope = app.Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<TContext>();

                var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();
                await db.Database.MigrateAsync();
                logger.LogInformation("Applied {Count} migration(s) for {Context}: {Migrations}",
                    pending.Count, typeof(TContext).Name, string.Join(", ", pending));

                if (seedTestData)
                    await seed(db);

                return;
            }
            catch (Exception ex) when (attempt < MaxAttempts)
            {
                logger.LogWarning("Database not ready ({Message}), retry {Attempt}/{Max} in {Delay}s",
                    ex.Message, attempt, MaxAttempts, RetryDelay.TotalSeconds);
                await Task.Delay(RetryDelay);
            }
        }
    }

    // Testdata indsættes med faste id'er (1, 2, 3 ...). Bagefter sættes tabellens
    // id-tæller til det højeste id, så næste række oprettet via API'et får næste tal
    // i stedet for at prøve at genbruge id 1.
    public static Task ResetIdSequenceAsync(this DbContext db, string table) =>
        db.Database.ExecuteSqlRawAsync(
            $"SELECT setval(pg_get_serial_sequence('{table}', 'Id'), (SELECT COALESCE(MAX(\"Id\"), 1) FROM {table}))");
}
