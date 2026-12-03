using System.Globalization;
using System.Net.Http.Json;

namespace CarRental.Web.Services;

// Taler med Car Service gennem API Gateway (/api/v1/cars).
// Søgning og anbefalinger er åbne; tilføj/ret/slet kræver Admin (JWT sendes med).
public class CarApiClient : ApiClientBase
{
    public CarApiClient(HttpClient http) : base(http)
    {
    }

    public Task<ApiResult<List<CarInfo>>> SearchAsync(string? location, CarType? type, CancellationToken ct = default)
    {
        var query = new List<string>();
        if (!string.IsNullOrWhiteSpace(location))
            query.Add($"location={Uri.EscapeDataString(location.Trim())}");
        if (type.HasValue)
            query.Add($"type={(int)type.Value}");

        var url = "api/v1/cars/search" + (query.Count > 0 ? "?" + string.Join("&", query) : "");
        return SendAsync<List<CarInfo>>(() => Http.GetAsync(url, ct), ct);
    }

    // "AI"-anbefaling ud fra antal passagerer og maks. pris pr. dag.
    public Task<ApiResult<List<CarInfo>>> RecommendAsync(int passengers, decimal maxPrice, CancellationToken ct = default)
    {
        var price = maxPrice.ToString(CultureInfo.InvariantCulture);
        return SendAsync<List<CarInfo>>(
            () => Http.GetAsync($"api/v1/cars/recommendations?passengers={passengers}&maxPrice={price}", ct), ct);
    }

    public Task<ApiResult<CarInfo>> AddAsync(CarInfo car, CancellationToken ct = default) =>
        SendAsync<CarInfo>(() => Http.PostAsJsonAsync("api/v1/cars", car, ct), ct);

    public Task<ApiResult<CarInfo>> UpdateAsync(CarInfo car, CancellationToken ct = default) =>
        SendAsync<CarInfo>(() => Http.PutAsJsonAsync($"api/v1/cars/{car.Id}", car, ct), ct);

    public Task<ApiResult<bool>> DeleteAsync(int carId, CancellationToken ct = default) =>
        SendAsync<bool>(() => Http.DeleteAsync($"api/v1/cars/{carId}", ct), ct);
}
