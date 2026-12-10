using System.Security.Cryptography;
using System.Text;
using CarRental.CarService.ReadModel;
using Microsoft.Extensions.Caching.Memory;

namespace CarRental.CarService.Ai;

// Caching (Cache-Aside) af AI-anbefalinger i hukommelsen (IMemoryCache).
//
// Hvorfor netop her: et svar fra Ollama tager flere sekunder, mens et opslag i
// hukommelsen tager nanosekunder. Samme spørgsmål (passagerer, maks-pris, ønsker)
// giver stort set samme svar, så det er spild at spørge sprogmodellen igen.
//
// Hvad gemmes: KUN bil-id'er og begrundelser fra sprogmodellen - aldrig pris eller
// ledighed. Ved et cache-hit slås bilerne op igen i read-modellen, og biler der ikke
// længere er ledige eller er blevet for dyre fjernes. Så cachen kan aldrig få en kunde
// til at se en bil, der ikke kan bookes.
//
// Fallback-svar (Ollama nede) caches ikke, så en kort Ollama-fejl ikke "hænger fast".
//
// Bevidst lokal cache: hver car-service-pod har sin egen. Et cache-miss koster kun et
// ekstra kald til Ollama, så en fælles cache (fx Redis) er ikke nødvendig her.
public class CachedCarRecommendationService : ICarRecommendationService
{
    public static readonly TimeSpan TimeToLive = TimeSpan.FromMinutes(10);
    private const string KeyPrefix = "car-reco:";

    private readonly ICarRecommendationService _inner;
    private readonly ICarQueryService _queries;
    private readonly IMemoryCache _cache;
    private readonly ILogger<CachedCarRecommendationService> _logger;

    public CachedCarRecommendationService(ICarRecommendationService inner, ICarQueryService queries,
        IMemoryCache cache, ILogger<CachedCarRecommendationService> logger)
    {
        _inner = inner;
        _queries = queries;
        _cache = cache;
        _logger = logger;
    }

    // Det der ligger i cachen: kun AI'ens valg, ikke bil-data.
    internal sealed record CachedPick(int CarId, string Reason);

    public async Task<CarRecommendationResult> RecommendAsync(int passengers, decimal maxPricePerDay, string? wishes,
        CancellationToken ct = default)
    {
        var key = BuildKey(passengers, maxPricePerDay, wishes);

        if (_cache.TryGetValue(key, out List<CachedPick>? cached) && cached is { Count: > 0 })
        {
            // Frisk opslag i read-modellen: kun biler der STADIG er ledige og under maks-pris.
            var current = await _queries.SearchAsync(
                new CarSearchCriteria(MaxPricePerDay: maxPricePerDay, MinPassengers: passengers), ct);
            var byId = current.ToDictionary(c => c.CarId);

            var picks = cached
                .Where(p => byId.ContainsKey(p.CarId))
                .Select(p => new CarRecommendation(byId[p.CarId], p.Reason))
                .ToList();

            if (picks.Count > 0)
            {
                _logger.LogInformation("AI recommendation served from cache ({Key})", key);
                return new CarRecommendationResult("AI (cached)", picks);
            }

            // Alle de cachede biler er blevet booket => spørg sprogmodellen igen.
        }

        var result = await _inner.RecommendAsync(passengers, maxPricePerDay, wishes, ct);

        if (result.Source == "AI" && result.Recommendations.Count > 0)
            _cache.Set(key,
                result.Recommendations.Select(r => new CachedPick(r.Car.CarId, r.Reason)).ToList(),
                new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeToLive });

        return result;
    }

    // Samme spørgsmål => samme nøgle. Ønskerne normaliseres (trim, små bogstaver, ét
    // mellemrum) og hashes, så nøglen er kort og ikke indeholder kundens fritekst.
    internal static string BuildKey(int passengers, decimal maxPricePerDay, string? wishes)
    {
        var normalized = string.Join(' ',
            (wishes ?? "").Trim().ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (normalized.Length > CarRecommendationService.MaxWishesLength)
            normalized = normalized[..CarRecommendationService.MaxWishesLength];

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..16].ToLowerInvariant();
        return $"{KeyPrefix}{passengers}:{maxPricePerDay.ToString(System.Globalization.CultureInfo.InvariantCulture)}:{hash}";
    }
}
