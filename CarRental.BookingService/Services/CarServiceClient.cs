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
