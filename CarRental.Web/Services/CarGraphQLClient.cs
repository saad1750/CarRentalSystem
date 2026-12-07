using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CarRental.Web.Services;

// Svar fra Car Service' GraphQL-API (via API Gateway: /graphql).
// type er GraphQL-enum'ens navn (ECONOMY, COMPACT, SUV, LUXURY, VAN).
public record CarListingDto(int CarId, string DisplayName, string Type, int PassengerCapacity,
    decimal PricePerDay, string Location);
public record CarRecommendationDto(CarListingDto Car, string Reason);
public record CarRecommendationResultDto(string Source, List<CarRecommendationDto> Recommendations);

// Taler med Car Service via GraphQL. Frontenden vælger selv felterne, så samme
// endpoint dækker både søgelisten og AI-anbefalingerne (ingen REST-endpoint pr. visning).
public class CarGraphQLClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private const string CarFields = "carId displayName type passengerCapacity pricePerDay location";

    private readonly HttpClient _http;

    public CarGraphQLClient(HttpClient http)
    {
        _http = http;
    }

    // from/to (UTC): kun biler uden reservation i perioden. Uden datoer: alle biler i drift.
    public async Task<List<CarListingDto>> SearchAsync(string? location, string? type, decimal? maxPrice,
        int? minPassengers, DateTime? from = null, DateTime? to = null, CancellationToken ct = default)
    {
        const string query = $$"""
            query Cars($location: String, $type: CarType, $maxPrice: Decimal, $minPassengers: Int, $from: DateTime, $to: DateTime) {
              cars(location: $location, type: $type, maxPricePerDay: $maxPrice, minPassengers: $minPassengers, from: $from, to: $to) {
                {{CarFields}}
              }
            }
            """;

        var data = await SendAsync(query, new
        {
            location = string.IsNullOrWhiteSpace(location) ? null : location,
            type = string.IsNullOrWhiteSpace(type) ? null : type,
            maxPrice,
            minPassengers,
            from = from?.ToUniversalTime().ToString("o"),
            to = to?.ToUniversalTime().ToString("o")
        }, ct);

        return data.GetProperty("cars").Deserialize<List<CarListingDto>>(Json) ?? new();
    }

    public async Task<CarRecommendationResultDto> RecommendAsync(int passengers, decimal maxPrice, string? wishes,
        CancellationToken ct = default)
    {
        const string query = $$"""
            query Recommend($passengers: Int!, $maxPrice: Decimal!, $wishes: String) {
              recommendCars(passengers: $passengers, maxPricePerDay: $maxPrice, wishes: $wishes) {
                source
                recommendations { reason car { {{CarFields}} } }
              }
            }
            """;

        var data = await SendAsync(query, new { passengers, maxPrice, wishes }, ct);
        return data.GetProperty("recommendCars").Deserialize<CarRecommendationResultDto>(Json)
               ?? new CarRecommendationResultDto("Fallback", new());
    }

    private async Task<JsonElement> SendAsync(string query, object variables, CancellationToken ct)
    {
        using var response = await _http.PostAsJsonAsync("graphql", new { query, variables }, ct);
        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadFromJsonAsync<GraphQLResponse>(Json, ct)
                   ?? throw new InvalidOperationException("Tomt GraphQL-svar.");

        if (body.Errors is { Count: > 0 })
            throw new InvalidOperationException("GraphQL-fejl: " + body.Errors[0].Message);

        return body.Data;
    }

    private sealed class GraphQLResponse
    {
        [JsonPropertyName("data")] public JsonElement Data { get; set; }
        [JsonPropertyName("errors")] public List<GraphQLError>? Errors { get; set; }
    }

    private sealed class GraphQLError
    {
        [JsonPropertyName("message")] public string Message { get; set; } = string.Empty;
    }
}
