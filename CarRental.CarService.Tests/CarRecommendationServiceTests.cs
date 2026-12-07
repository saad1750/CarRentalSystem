using CarRental.CarService.Ai;
using CarRental.CarService.Models;
using CarRental.CarService.ReadModel;
using CarRental.Shared.DTOs;
using CarRental.Shared.Enums;
using Microsoft.Extensions.Logging.Abstractions;

namespace CarRental.CarService.Tests;

// Unit tests af AI-anbefalingen. Ingen database og ingen Ollama: begge erstattes
// af fakes, så testene er hurtige og deterministiske.
[TestFixture]
public class CarRecommendationServiceTests
{
    private static readonly List<CarListing> Candidates = new()
    {
        Listing(1, "Fiat 500", 249m, CarType.Economy),
        Listing(6, "Toyota RAV4 Hybrid", 649m),
        Listing(9, "Mercedes-Benz Vito Tourer", 849m),
        Listing(10, "Volkswagen Caravelle", 899m)
    };

    private static CarListing Listing(int id, string name, decimal price, CarType type = CarType.SUV) => new()
    {
        CarId = id, DisplayName = name, PricePerDay = price, PassengerCapacity = 5,
        Type = type, Location = "København", Status = CarAvailabilityStatus.Available, IsAvailable = true
    };

    private static CarRecommendationService CreateSut(ILlmClient llm, List<CarListing>? candidates = null) =>
        new(new FakeQueries(candidates ?? Candidates), llm, NullLogger<CarRecommendationService>.Instance);

    [Test]
    public async Task ValidAiAnswer_IsUsed()
    {
        var llm = new FakeLlm("""{"recommendations":[{"carId":9,"reason":"Plads til hele familien"},{"carId":6,"reason":"Hybrid"}]}""");

        var result = await CreateSut(llm).RecommendAsync(5, 1000m, "familieferie");

        Assert.That(result.Source, Is.EqualTo("AI"));
        Assert.That(result.Recommendations.Select(r => r.Car.CarId), Is.EqualTo(new[] { 9, 6 }));
        Assert.That(result.Recommendations[0].Reason, Is.EqualTo("Plads til hele familien"));
    }

    [Test]
    public async Task UnknownCarIds_FromAi_AreIgnored()
    {
        // Modellen "hallucinerer" bil 999, som ikke er blandt kandidaterne.
        var llm = new FakeLlm("""{"recommendations":[{"carId":999,"reason":"findes ikke"},{"carId":1,"reason":"billig"}]}""");

        var result = await CreateSut(llm).RecommendAsync(2, 1000m, null);

        Assert.That(result.Recommendations.Select(r => r.Car.CarId), Is.EqualTo(new[] { 1 }));
    }

    [Test]
    public async Task OllamaDown_FallsBackToCheapest()
    {
        var llm = new FakeLlm(new HttpRequestException("Connection refused"));

        var result = await CreateSut(llm).RecommendAsync(2, 1000m, null);

        Assert.That(result.Source, Is.EqualTo("Fallback"));
        Assert.That(result.Recommendations.Select(r => r.Car.CarId), Is.EqualTo(new[] { 1, 6, 9 }));
    }

    [Test]
    public async Task OllamaTimeout_FallsBack()
    {
        // HttpClient.Timeout giver en TaskCanceledException, selvom kalderen ikke har annulleret.
        var llm = new FakeLlm(new TaskCanceledException("timeout"));

        var result = await CreateSut(llm).RecommendAsync(2, 1000m, null);

        Assert.That(result.Source, Is.EqualTo("Fallback"));
    }

    [Test]
    public async Task GarbageAnswer_FallsBack()
    {
        var result = await CreateSut(new FakeLlm("det her er ikke json")).RecommendAsync(2, 1000m, null);

        Assert.That(result.Source, Is.EqualTo("Fallback"));
    }

    [Test]
    public async Task NoCandidates_DoesNotCallAi()
    {
        var llm = new FakeLlm("""{"recommendations":[]}""");

        var result = await CreateSut(llm, new List<CarListing>()).RecommendAsync(20, 100m, null);

        Assert.That(result.Recommendations, Is.Empty);
        Assert.That(llm.Calls, Is.EqualTo(0));
    }

    [Test]
    public void Parse_AcceptsStringIdsAndBareArray()
    {
        var picks = CarRecommendationService.ParseRecommendations("""[{"id":"6","reason":"ok"}]""", Candidates);

        Assert.That(picks.Single().Car.CarId, Is.EqualTo(6));
    }

    [Test]
    public void Prompt_ContainsOnlyCandidates_AndTruncatesWishes()
    {
        var prompt = CarRecommendationService.BuildPrompt(5, 900m, new string('x', 1000), Candidates);

        Assert.That(prompt, Does.Contain("9 | Mercedes-Benz Vito Tourer"));
        Assert.That(prompt, Does.Not.Contain(new string('x', CarRecommendationService.MaxWishesLength + 1)));
    }

    [Test]
    public void BuildPrompt_GivesModelFactualSizeForEachCar()
    {
        // Små modeller gætter ellers forkert (fx at en Fiat 500 er en stor bil).
        var prompt = CarRecommendationService.BuildPrompt(2, 900m, "meget bagage", Candidates);

        Assert.That(prompt, Does.Contain("lille bybil"));
        Assert.That(prompt, Does.Contain("stor bagageplads"));
        Assert.That(prompt, Does.Contain("Find ikke på egenskaber"));
    }

    // ---------- Fakes ----------

    private sealed class FakeLlm : ILlmClient
    {
        private readonly string? _answer;
        private readonly Exception? _error;
        public int Calls { get; private set; }

        public FakeLlm(string answer) => _answer = answer;
        public FakeLlm(Exception error) => _error = error;

        public Task<string> GenerateJsonAsync(string prompt, CancellationToken ct = default)
        {
            Calls++;
            return _error is null ? Task.FromResult(_answer!) : Task.FromException<string>(_error);
        }
    }

    private sealed class FakeQueries(List<CarListing> candidates) : ICarQueryService
    {
        public Task<List<CarListing>> SearchAsync(CarSearchCriteria criteria, CancellationToken ct = default) =>
            Task.FromResult(candidates);

        public Task<PagedResult<CarListing>> SearchPageAsync(
            CarSearchCriteria criteria, int page, int pageSize, CancellationToken ct = default) =>
            Task.FromResult(new PagedResult<CarListing>
            {
                Items = candidates.Skip((page - 1) * pageSize).Take(pageSize).ToList(),
                Page = page, PageSize = pageSize, TotalCount = candidates.Count
            });

        public Task<CarListing?> GetByIdAsync(int carId, CancellationToken ct = default) =>
            Task.FromResult(candidates.FirstOrDefault(c => c.CarId == carId));

        public Task<List<Car>> GetDeletedAsync(CancellationToken ct = default) =>
            Task.FromResult(new List<Car>());
    }
}
