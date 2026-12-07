using System.Net.Http.Json;
using CarRental.Shared.DTOs;

namespace CarRental.BookingService.Services;

public class CarServiceClient : ICarServiceClient
{
    private readonly HttpClient _httpClient;

    // Named HttpClient "CarService" er sat op i Program.cs med adresse fra appsettings.
    public CarServiceClient(IHttpClientFactory httpClientFactory)
    {
        _httpClient = httpClientFactory.CreateClient("CarService");
    }

    public async Task<CarAvailabilityResponseDto?> CheckAvailabilityAsync(int carId, DateTime start, DateTime end)
    {
        var response = await _httpClient.PostAsJsonAsync("api/car/availability", new CarAvailabilityRequestDto
        {
            CarId = carId,
            StartDate = start,
            EndDate = end
        });

        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<CarAvailabilityResponseDto>()
            : null;
    }

    // Car Service' eksisterende søgning returnerer alle ledige biler med fuld info.
    // Kaldes før reservationen, mens bilen stadig er ledig, og finder bilen på id.
    // Fejler kaldet, returneres null, og bookingen laves uden bilinfo.
    public async Task<CarDetailsDto?> GetCarDetailsAsync(int carId)
    {
        try
        {
            var cars = await _httpClient.GetFromJsonAsync<List<CarDetailsDto>>("api/car/search");
            return cars?.FirstOrDefault(c => c.Id == carId);
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    public async Task<bool> TryReserveAsync(int carId, DateTime start, DateTime end)
    {
        var response = await _httpClient.PostAsJsonAsync($"api/car/{carId}/reserve", Period(start, end));
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> ReleaseAsync(int carId, DateTime start, DateTime end)
    {
        try
        {
            var response = await _httpClient.PostAsJsonAsync($"api/car/{carId}/release", Period(start, end));
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    // Perioden sendes altid som UTC, så Car Service gemmer de samme tidspunkter som bookingen.
    private static object Period(DateTime start, DateTime end) => new
    {
        startDate = DateTime.SpecifyKind(start, start.Kind == DateTimeKind.Unspecified ? DateTimeKind.Utc : start.Kind).ToUniversalTime(),
        endDate = DateTime.SpecifyKind(end, end.Kind == DateTimeKind.Unspecified ? DateTimeKind.Utc : end.Kind).ToUniversalTime()
    };
}
