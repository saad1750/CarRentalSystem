using System.Net.Http.Json;
using System.Text.Json;

namespace CarRental.Web.Services;

// Bruges af booking-siden og admin (flådestyring). Søgning og AI-anbefaling ligger i CarGraphQLClient.
//   REST    GET    /api/v1/cars/{id}   – én bil (også hvis den er udlejet)
//   GraphQL cars(onlyAvailable: false) – hele flåden til admin
//   REST    POST/PUT/DELETE /api/v1/cars – kræver Admin (JWT sendes med)
public class CarApiClient : ApiClientBase
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public CarApiClient(HttpClient http) : base(http)
    {
    }

    public Task<ApiResult<CarInfo>> GetByIdAsync(int carId, CancellationToken ct = default) =>
        SendAsync<CarInfo>(() => Http.GetAsync($"api/v1/cars/{carId}", ct), ct);

    // Hele flåden inkl. reserverede, udlejede og biler på værksted (GraphQL vælger felterne).
    public async Task<ApiResult<List<CarInfo>>> GetAllAsync(CancellationToken ct = default)
    {
        const string query = "{ cars(onlyAvailable: false) { carId make model type passengerCapacity pricePerDay location status } }";
        try
        {
            using var response = await Http.PostAsJsonAsync("graphql", new { query }, ct);
            response.EnsureSuccessStatusCode();

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            if (doc.RootElement.TryGetProperty("errors", out var errors) && errors.GetArrayLength() > 0)
                return ApiResult<List<CarInfo>>.Fail("Kunne ikke hente flåden (GraphQL-fejl).");

            var cars = doc.RootElement.GetProperty("data").GetProperty("cars").EnumerateArray()
                .Select(c => new CarInfo(
                    c.GetProperty("carId").GetInt32(),
                    c.GetProperty("make").GetString() ?? "",
                    c.GetProperty("model").GetString() ?? "",
                    Labels.ParseCarType(c.GetProperty("type").GetString() ?? ""),
                    c.GetProperty("passengerCapacity").GetInt32(),
                    c.GetProperty("pricePerDay").GetDecimal(),
                    c.GetProperty("location").GetString() ?? "",
                    Enum.TryParse<CarStatus>((c.GetProperty("status").GetString() ?? "").Replace("_", ""), true, out var s)
                        ? s : CarStatus.Available))
                .OrderBy(c => c.Id)
                .ToList();
            return ApiResult<List<CarInfo>>.Success(cars);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or KeyNotFoundException)
        {
            return ApiResult<List<CarInfo>>.Fail("Kunne ikke hente flåden lige nu.");
        }
    }

    public Task<ApiResult<CarInfo>> AddAsync(CarInfo car, CancellationToken ct = default) =>
        SendAsync<CarInfo>(() => Http.PostAsJsonAsync("api/v1/cars", car, Json, ct), ct);

    public Task<ApiResult<CarInfo>> UpdateAsync(CarInfo car, CancellationToken ct = default) =>
        SendAsync<CarInfo>(() => Http.PutAsJsonAsync($"api/v1/cars/{car.Id}", car, Json, ct), ct);

    // Tombstone: bilen markeres som slettet i Car Service, rækken bliver af hensyn til historik.
    // Admin og medarbejdere: sæt bilen i drift (Available) eller på værksted (InMaintenance).
    public Task<ApiResult<CarInfo>> SetStatusAsync(int carId, CarStatus status, CancellationToken ct = default) =>
        SendAsync<CarInfo>(() => Http.PutAsJsonAsync($"api/v1/cars/{carId}/status", new { status }, Json, ct), ct);

    public Task<ApiResult<bool>> DeleteAsync(int carId, CancellationToken ct = default) =>
        SendAsync<bool>(() => Http.DeleteAsync($"api/v1/cars/{carId}", ct), ct);
}
