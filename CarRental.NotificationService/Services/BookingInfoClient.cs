using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace CarRental.NotificationService.Services;

public record CustomerContact(string FullName, string Email);

// Henter det, kvitteringen skal bruge, men som ikke står i BookingConfirmedEvent:
// kundens navn og mailadresse (User Service) og bilens navn (Car Service).
public interface IBookingInfoClient
{
    Task<CustomerContact?> GetCustomerAsync(int customerId, CancellationToken ct = default);
    Task<string?> GetCarNameAsync(int carId, CancellationToken ct = default);
}

// Sektionen "Services" (i Docker: Services__UserService, Services__CarService).
public class ServiceUrlOptions
{
    public const string SectionName = "Services";

    public string? UserService { get; set; }
    public string? CarService { get; set; }
}

// Sektionen "Jwt" – samme Issuer/Audience/Key som User Service udsteder tokens med.
public class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Issuer { get; set; } = "CarRental.UserService";
    public string Audience { get; set; } = "CarRental";
    public string? Key { get; set; }
}

// Fejler et opslag, returneres null, og kvitteringen sendes uden det felt (eller slet ikke,
// hvis mailadressen mangler). Et opslag må aldrig få beskeden til at fejle.
public class BookingInfoClient : IBookingInfoClient
{
    public const string HttpClientName = "booking-info";

    // Notification Service er ikke en bruger, så den laver selv et token, der kun gælder i 2 minutter,
    // signeret med den fælles JWT-nøgle. Rollen "Service" giver kun adgang til kundens navn og mail
    // (GET /api/v1/users/{id}/contact) – ikke til alt det, en medarbejder må (mindst mulige rettigheder).
    internal const string ServiceRole = "Service";
    internal const string ServiceSubject = "notification-service";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ServiceUrlOptions _urls;
    private readonly JwtOptions _jwt;
    private readonly ILogger<BookingInfoClient> _logger;

    public BookingInfoClient(
        IHttpClientFactory httpClientFactory,
        IOptions<ServiceUrlOptions> urls,
        IOptions<JwtOptions> jwt,
        ILogger<BookingInfoClient> logger)
    {
        _httpClientFactory = httpClientFactory;
        _urls = urls.Value;
        _jwt = jwt.Value;
        _logger = logger;
    }

    public async Task<CustomerContact?> GetCustomerAsync(int customerId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_urls.UserService) || string.IsNullOrWhiteSpace(_jwt.Key))
        {
            _logger.LogWarning("Services:UserService or Jwt:Key is not configured, cannot look up customer {CustomerId}", customerId);
            return null;
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Combine(_urls.UserService, $"api/v1/users/{customerId}/contact"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", CreateServiceToken());

            using var response = await _httpClientFactory.CreateClient(HttpClientName).SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("User Service returned {Status} for customer {CustomerId}", (int)response.StatusCode, customerId);
                return null;
            }

            var user = await response.Content.ReadFromJsonAsync<UserResponse>(cancellationToken: ct);
            return string.IsNullOrWhiteSpace(user?.Email) ? null : new CustomerContact(user.FullName ?? string.Empty, user.Email);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException)
        {
            _logger.LogWarning(ex, "Could not look up customer {CustomerId} in User Service", customerId);
            return null;
        }
    }

    public async Task<string?> GetCarNameAsync(int carId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_urls.CarService))
            return null;

        try
        {
            // GET /api/v1/cars/{id} er åben (kræver ikke login).
            using var response = await _httpClientFactory.CreateClient(HttpClientName)
                .GetAsync(Combine(_urls.CarService, $"api/v1/cars/{carId}"), ct);
            if (!response.IsSuccessStatusCode)
                return null;

            var car = await response.Content.ReadFromJsonAsync<CarResponse>(cancellationToken: ct);
            return string.IsNullOrWhiteSpace(car?.DisplayName) ? null : car.DisplayName;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException)
        {
            _logger.LogWarning(ex, "Could not look up car {CarId} in Car Service", carId);
            return null;
        }
    }

    internal string CreateServiceToken()
    {
        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwt.Key!)), SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: _jwt.Issuer,
            audience: _jwt.Audience,
            claims: new[]
            {
                new Claim(JwtRegisteredClaimNames.Sub, ServiceSubject),
                new Claim("role", ServiceRole)
            },
            expires: DateTime.UtcNow.AddMinutes(2),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static Uri Combine(string baseUrl, string path) => new(new Uri(baseUrl.TrimEnd('/') + "/"), path);

    private sealed record UserResponse(string? FullName, string? Email);
    private sealed record CarResponse(string? DisplayName);
}
