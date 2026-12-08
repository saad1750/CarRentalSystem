using System.Net.Http.Headers;
using System.Net.Http.Json;
using CarRental.Shared.DTOs;

namespace CarRental.BookingService.Services;

public class UserServiceClient : IUserServiceClient
{
    private readonly HttpClient _httpClient;
    private readonly ServiceTokenFactory _serviceTokens;

    // Named HttpClient "UserService" er sat op i Program.cs med adresse fra appsettings.
    public UserServiceClient(IHttpClientFactory httpClientFactory, ServiceTokenFactory serviceTokens)
    {
        _httpClient = httpClientFactory.CreateClient("UserService");
        _serviceTokens = serviceTokens;
    }

    public async Task<CustomerEligibilityDto?> CheckEligibilityAsync(int customerId, DateTime validUntil)
    {
        var until = Uri.EscapeDataString(validUntil.ToUniversalTime().ToString("o"));
        var response = await _httpClient.GetAsync($"api/v1/users/{customerId}/eligibility?validUntil={until}");

        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<CustomerEligibilityDto>()
            : null;
    }

    // Kundens navn og e-mail er personoplysninger, så endpointet kræver login: Booking Service
    // sender sin egen kortlivede service-token (rollen "Service", se ServiceTokenFactory).
    public async Task<CustomerContact?> GetCustomerAsync(int customerId)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"api/v1/users/{customerId}/contact");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _serviceTokens.CreateToken());

            using var response = await _httpClient.SendAsync(request);
            return response.IsSuccessStatusCode
                ? await response.Content.ReadFromJsonAsync<CustomerContact>()
                : null;
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }
}
