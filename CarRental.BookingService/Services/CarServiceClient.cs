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

    // Bilinfo til snapshot på bookingen. Kaldes før reservationen.
    // Fejler kaldet, returneres null, og bookingen laves uden bilinfo.
    public async Task<CarDetailsDto?> GetCarDetailsAsync(int carId)
    {
        try
        {
            // Én bil direkte (Car Service' GET /api/v1/cars/{id}). Før blev hele søgningen hentet
            // og filtreret her, men søgningen er nu delt i sider, så bilen kunne ligge på en anden side.
            var response = await _httpClient.GetAsync($"api/v1/cars/{carId}");
            return response.IsSuccessStatusCode
                ? await response.Content.ReadFromJsonAsync<CarDetailsDto>()
                : null;
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    public async Task<bool> TryReserveAsync(int carId)
    {
        var response = await _httpClient.PostAsync($"api/car/{carId}/reserve", content: null);
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> ReleaseAsync(int carId)
    {
        try
        {
            var response = await _httpClient.PostAsync($"api/car/{carId}/release", content: null);
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }
}
