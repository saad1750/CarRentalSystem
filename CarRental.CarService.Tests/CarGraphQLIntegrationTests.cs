using System.Text.Json;
using CarRental.CarService.Ai;
using CarRental.CarService.Data;
using CarRental.CarService.GraphQL;
using CarRental.CarService.ReadModel;
using HotChocolate;
using HotChocolate.Execution;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;

namespace CarRental.CarService.Tests;

// Integrationstest af GraphQL-API'et (læse-siden i CQRS).
// Hele kæden køres: GraphQL-query -> HotChocolate-skema -> CarQueries -> CarQueryService
// -> read-modellen i en rigtig PostgreSQL (Testcontainers). Kun sprogmodellen (Ollama)
// er erstattet af en fake, så testen ikke afhænger af en kørende AI.
// Car Service' egen kode ændres ikke: skemaet bygges med samme CarQueries som i Program.cs.
// Kræver at Docker Desktop kører.
[TestFixture]
public class CarGraphQLIntegrationTests
{
    private PostgreSqlContainer _postgres = null!;
    private IRequestExecutor _graphql = null!;
    private ServiceProvider _services = null!;

    [OneTimeSetUp]
    public async Task StartPostgresAndBuildSchema()
    {
        _postgres = new PostgreSqlBuilder().WithImage("postgres:16-alpine").Build();
        await _postgres.StartAsync();

        var connectionString = new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString())
        {
            Database = "car_graphql_test"
        }.ConnectionString;

        // Samme registreringer som Program.cs, bortset fra Ollama.
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContextFactory<CarDbContext>(o => o.UseNpgsql(connectionString));
        services.AddScoped<ICarQueryService, CarQueryService>();
        services.AddSingleton<ILlmClient, OfflineLlmClient>();
        services.AddScoped<ICarRecommendationService, CarRecommendationService>();
        services.AddGraphQLServer().AddQueryType<CarQueries>();
        _services = services.BuildServiceProvider();

        // Opret tabeller, indsæt de 10 testbiler og byg read-modellen, ligesom ved opstart.
        await using (var db = await _services.GetRequiredService<IDbContextFactory<CarDbContext>>().CreateDbContextAsync())
        {
            await db.Database.EnsureCreatedAsync();
            await CarSeedData.SeedAsync(db);
            await CarListingProjector.RebuildAsync(db);
        }

        _graphql = await _services.GetRequestExecutorAsync();
    }

    [OneTimeTearDown]
    public async Task StopPostgres()
    {
        await _services.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    // Sender en GraphQL-query og returnerer svaret som JSON (samme format som klienten får).
    private async Task<JsonElement> QueryAsync(string query)
    {
        var result = await _graphql.ExecuteAsync(query);
        return JsonDocument.Parse(result.ToJson()).RootElement;
    }

    private static int[] CarIds(JsonElement cars) =>
        cars.EnumerateArray().Select(c => c.GetProperty("carId").GetInt32()).ToArray();

    // ---------- cars ----------

    [Test]
    public async Task Cars_Default_ReturnsOnlyAvailableCars_SortedByPrice()
    {
        var json = await QueryAsync("{ cars { carId pricePerDay } }");

        // Bil 3, 4, 5 og 8 er udlejet, reserveret eller på værksted og må ikke komme med.
        Assert.That(CarIds(json.GetProperty("data").GetProperty("cars")),
            Is.EqualTo(new[] { 2, 1, 6, 9, 10, 7 }));
    }

    [Test]
    public async Task Cars_OnlyAvailableFalse_ReturnsWholeFleet()
    {
        var json = await QueryAsync("{ cars(onlyAvailable: false) { carId } }");

        Assert.That(json.GetProperty("data").GetProperty("cars").GetArrayLength(), Is.EqualTo(10));
    }

    [Test]
    public async Task Cars_FilterByTypeAndPassengers_ReturnsMatchingCar()
    {
        var json = await QueryAsync("{ cars(type: VAN, minPassengers: 9) { carId displayName passengerCapacity } }");

        var cars = json.GetProperty("data").GetProperty("cars");
        Assert.That(CarIds(cars), Is.EqualTo(new[] { 10 }));
        Assert.That(cars[0].GetProperty("displayName").GetString(), Is.EqualTo("Volkswagen Caravelle"));
    }

    // ---------- carById ----------

    [Test]
    public async Task CarById_KnownCar_ReturnsOnlyRequestedFields()
    {
        var json = await QueryAsync("{ carById(carId: 7) { displayName pricePerDay } }");

        var car = json.GetProperty("data").GetProperty("carById");
        Assert.That(car.GetProperty("displayName").GetString(), Is.EqualTo("BMW 5 Series"));
        Assert.That(car.GetProperty("pricePerDay").GetDecimal(), Is.EqualTo(1099m));
        // GraphQL returnerer kun de felter klienten bad om.
        Assert.That(car.TryGetProperty("location", out _), Is.False);
    }

    [Test]
    public async Task CarById_UnknownCar_ReturnsNull()
    {
        var json = await QueryAsync("{ carById(carId: 999) { carId } }");

        Assert.That(json.GetProperty("data").GetProperty("carById").ValueKind, Is.EqualTo(JsonValueKind.Null));
    }

    // ---------- recommendCars ----------

    [Test]
    public async Task RecommendCars_WhenAiIsDown_ReturnsRuleBasedFallback()
    {
        var json = await QueryAsync(
            "{ recommendCars(passengers: 5, maxPricePerDay: 700) { source recommendations { car { carId } } } }");

        var result = json.GetProperty("data").GetProperty("recommendCars");
        Assert.That(result.GetProperty("source").GetString(), Is.EqualTo("Fallback"));

        // Kun ledige biler med mindst 5 pladser og højst 700 kr/dag, billigste først.
        var ids = result.GetProperty("recommendations").EnumerateArray()
            .Select(r => r.GetProperty("car").GetProperty("carId").GetInt32()).ToArray();
        Assert.That(ids, Is.EqualTo(new[] { 1, 6 }));
    }

    // ---------- skema-validering ----------

    [Test]
    public async Task UnknownField_IsRejectedByTheSchema()
    {
        var json = await QueryAsync("{ cars { carId secretField } }");

        Assert.That(json.TryGetProperty("errors", out var errors), Is.True);
        Assert.That(errors.GetArrayLength(), Is.GreaterThan(0));
        Assert.That(json.TryGetProperty("data", out _), Is.False);
    }

    // Fake for Ollama: opfører sig som når AI'en er nede, så servicen skal bruge fallback.
    private sealed class OfflineLlmClient : ILlmClient
    {
        public Task<string> GenerateJsonAsync(string prompt, CancellationToken ct = default) =>
            throw new HttpRequestException("Ollama er ikke tilgængelig i testen");
    }
}
