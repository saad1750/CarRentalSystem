using CarRental.CarService.Ai;
using CarRental.CarService.Models;
using CarRental.CarService.ReadModel;
using CarRental.Shared.DTOs;
using CarRental.Shared.Enums;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;

namespace CarRental.CarService.Tests;

// Unit tests af cachen foran AI-anbefalingen. Ollama erstattes af en fake der tæller kald.
[TestFixture]
public class CachedCarRecommendationServiceTests
{
    private const string AiAnswer = """{"recommendations":[{"carId":9,"reason":"Plads til hele familien"},{"carId":6,"reason":"Hybrid"}]}""";

    private List<CarListing> _available = null!;
    private CountingLlm _llm = null!;
    private IMemoryCache _cache = null!;

    [SetUp]
    public void SetUp()
    {
        _available = new List<CarListing> { Listing(1, "Fiat 500", 249m), Listing(6, "Toyota RAV4", 649m), Listing(9, "Mercedes Vito", 849m) };
        _llm = new CountingLlm(AiAnswer);
        _cache = new MemoryCache(new MemoryCacheOptions());
    }

    private static CarListing Listing(int id, string name, decimal price) => new()
    {
        CarId = id, DisplayName = name, PricePerDay = price, PassengerCapacity = 5,
        Type = CarType.SUV, Location = "København", Status = CarAvailabilityStatus.Available, IsAvailable = true
    };

    [TearDown]
    public void TearDown() => _cache.Dispose();

    private CachedCarRecommendationService CreateSut()
    {
        var queries = new FakeQueries(() => _available);
        var inner = new CarRecommendationService(queries, _llm, NullLogger<CarRecommendationService>.Instance);
        return new CachedCarRecommendationService(inner, queries, _cache,
            NullLogger<CachedCarRecommendationService>.Instance);
    }

    [Test]
    public async Task SameQuestionTwice_OllamaIsOnlyAskedOnce()
    {
        var sut = CreateSut();

        var first = await sut.RecommendAsync(5, 1000m, "familieferie");
        var second = await sut.RecommendAsync(5, 1000m, "  Familieferie ");   // samme ønske, anden skrivemåde

        Assert.That(_llm.Calls, Is.EqualTo(1));
        Assert.That(first.Source, Is.EqualTo("AI"));
        Assert.That(second.Source, Is.EqualTo("AI (cached)"));
        Assert.That(second.Recommendations.Select(r => r.Car.CarId), Is.EqualTo(new[] { 9, 6 }));
        Assert.That(second.Recommendations[0].Reason, Is.EqualTo("Plads til hele familien"));
    }

    [Test]
    public async Task DifferentQuestion_IsNotServedFromCache()
    {
        var sut = CreateSut();

        await sut.RecommendAsync(5, 1000m, "familieferie");
        await sut.RecommendAsync(5, 1000m, "billig bybil");
        await sut.RecommendAsync(2, 1000m, "familieferie");

        Assert.That(_llm.Calls, Is.EqualTo(3));
    }

    [Test]
    public async Task CarBookedAfterCaching_IsRemovedFromCachedAnswer()
    {
        var sut = CreateSut();
        await sut.RecommendAsync(5, 1000m, null);

        // Bil 9 bliver booket => den er ikke længere i read-modellens søgning.
        _available.RemoveAll(c => c.CarId == 9);
        var result = await sut.RecommendAsync(5, 1000m, null);

        Assert.That(_llm.Calls, Is.EqualTo(1));
        Assert.That(result.Recommendations.Select(r => r.Car.CarId), Is.EqualTo(new[] { 6 }));
    }

    [Test]
    public async Task CachedAnswer_UsesCurrentPrice_NotTheCachedOne()
    {
        var sut = CreateSut();
        await sut.RecommendAsync(5, 1000m, null);

        _available.Single(c => c.CarId == 6).PricePerDay = 699m;
        var result = await sut.RecommendAsync(5, 1000m, null);

        Assert.That(result.Recommendations.Single(r => r.Car.CarId == 6).Car.PricePerDay, Is.EqualTo(699m));
    }

    [Test]
    public async Task AllCachedCarsGone_AsksOllamaAgain()
    {
        var sut = CreateSut();
        await sut.RecommendAsync(5, 1000m, null);

        _available.RemoveAll(c => c.CarId is 6 or 9);
        _llm.Answer = """{"recommendations":[{"carId":1,"reason":"Den eneste ledige"}]}""";
        var result = await sut.RecommendAsync(5, 1000m, null);

        Assert.That(_llm.Calls, Is.EqualTo(2));
        Assert.That(result.Source, Is.EqualTo("AI"));
        Assert.That(result.Recommendations.Single().Car.CarId, Is.EqualTo(1));
    }

    [Test]
    public async Task FallbackAnswer_IsNotCached()
    {
        _llm.Error = new HttpRequestException("Ollama nede");
        var sut = CreateSut();

        var first = await sut.RecommendAsync(5, 1000m, null);
        _llm.Error = null;   // Ollama er oppe igen
        var second = await sut.RecommendAsync(5, 1000m, null);

        Assert.That(first.Source, Is.EqualTo("Fallback"));
        Assert.That(second.Source, Is.EqualTo("AI"));
    }

    [Test]
    public void Key_DoesNotContainCustomerText()
    {
        var key = CachedCarRecommendationService.BuildKey(5, 899.5m, "min adresse er Vej 1");

        Assert.That(key, Does.StartWith("car-reco:5:899.5:"));
        Assert.That(key, Does.Not.Contain("adresse"));
    }

    // ---------- Fakes ----------

    private sealed class CountingLlm(string answer) : ILlmClient
    {
        public string Answer { get; set; } = answer;
        public Exception? Error { get; set; }
        public int Calls { get; private set; }

        public Task<string> GenerateJsonAsync(string prompt, CancellationToken ct = default)
        {
            Calls++;
            return Error is null ? Task.FromResult(Answer) : Task.FromException<string>(Error);
        }
    }

    private sealed class FakeQueries(Func<List<CarListing>> available) : ICarQueryService
    {
        public Task<List<CarListing>> SearchAsync(CarSearchCriteria criteria, CancellationToken ct = default) =>
            Task.FromResult(available()
                .Where(c => criteria.MaxPricePerDay is null || c.PricePerDay <= criteria.MaxPricePerDay)
                .ToList());

        public Task<PagedResult<CarListing>> SearchPageAsync(
            CarSearchCriteria criteria, int page, int pageSize, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<CarListing?> GetByIdAsync(int carId, CancellationToken ct = default) =>
            Task.FromResult(available().FirstOrDefault(c => c.CarId == carId));

        public Task<List<Car>> GetDeletedAsync(CancellationToken ct = default) =>
            Task.FromResult(new List<Car>());
    }
}
