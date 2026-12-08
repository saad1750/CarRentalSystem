using Microsoft.EntityFrameworkCore;

namespace CarRental.PaymentService.Data;

// Køres én gang ved opstart (se Program.cs):
//  1. venter på at databasen er klar (Postgres-containeren kan være lidt længere om at starte)
//  2. kører alle EF Core Migrations, der ikke er kørt endnu (se mappen Migrations/)
//  3. indsætter testdata, hvis "Database:SeedTestData" er true og tabellerne er tomme
//
// Migrations i stedet for EnsureCreated: hver ændring af skemaet er en versioneret
// fil i git, og en eksisterende database opdateres uden at blive slettet.
// Ny ændring i modellen:  dotnet ef migrations add <Navn> --project CarRental.PaymentService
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

                // Kører alle migrations der ikke er kørt endnu (versioneret skema, se Migrations/).
                await db.Database.MigrateAsync();
                logger.LogInformation("Database migrated for {Context}", typeof(TContext).Name);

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
    //
    // Sikkerhed (SQL injection): et tabelnavn kan ikke sendes som SQL-parameter, så det indsættes
    // i teksten. Derfor accepteres kun et rent tabelnavn (små bogstaver og _), og det sættes i
    // anførselstegn. Navnet kommer altid fra vores egen seed-kode, aldrig fra en bruger.
    // Til pg_get_serial_sequence sendes det som en rigtig parameter ({0}).
    public static Task ResetIdSequenceAsync(this DbContext db, string table)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(table, "^[a-z_]+$"))
            throw new ArgumentException($"Ugyldigt tabelnavn: {table}", nameof(table));

        var sql = "SELECT setval(pg_get_serial_sequence({0}, 'Id'), (SELECT COALESCE(MAX(\"Id\"), 1) FROM \"" + table + "\"))";
        return db.Database.ExecuteSqlRawAsync(sql, table);
    }
}