using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace CarRental.Web.Services;

// Svar fra User Service (POST /api/v1/auth/login og /api/v1/auth/google) via API Gateway.
public record UserInfo(int Id, string FullName, string Email, string Role);
public record LoginResult(string Token, DateTime ExpiresAt, UserInfo User);

// Taler med User Service gennem API Gateway – frontend kender kun gatewayens adresse.
public class AuthApiClient
{
    // Claim-navn hvor JWT'en gemmes i login-cookien, så andre sider kan sende den videre.
    public const string AccessTokenClaim = "access_token";

    private readonly HttpClient _http;

    public AuthApiClient(HttpClient http)
    {
        _http = http;
    }

    public async Task<LoginResult?> LoginAsync(string email, string password, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/v1/auth/login", new { email, password }, ct);
        return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<LoginResult>(ct) : null;
    }

    public async Task<LoginResult?> GoogleLoginAsync(string idToken, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/v1/auth/google", new { idToken }, ct);
        return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<LoginResult>(ct) : null;
    }

    // Opret kunde. User Service logger kunden ind med det samme og sender en JWT tilbage.
    public async Task<(LoginResult? Result, string? Error)> RegisterAsync(object request, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/v1/auth/register", request, ct);
        if (response.IsSuccessStatusCode)
            return (await response.Content.ReadFromJsonAsync<LoginResult>(ct), null);

        return (null, response.StatusCode switch
        {
            System.Net.HttpStatusCode.Conflict => "Der findes allerede en bruger med denne email.",
            System.Net.HttpStatusCode.BadRequest => "Tjek dine oplysninger og prøv igen.",
            _ => $"Kunne ikke oprette brugeren lige nu ({(int)response.StatusCode})."
        });
    }

    // Laver cookie-identiteten ud fra vores egen JWT-login (både email/kodeord og Google).
    // Rollen kommer fra User Service, så [Authorize(Roles = "Admin")] virker på Razor Pages.
    public static ClaimsPrincipal CreatePrincipal(LoginResult result)
    {
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, result.User.Id.ToString()),
            new Claim(ClaimTypes.Name, result.User.FullName),
            new Claim(ClaimTypes.Email, result.User.Email),
            new Claim(ClaimTypes.Role, result.User.Role),
            new Claim(AccessTokenClaim, result.Token)
        }, CookieAuthenticationDefaults.AuthenticationScheme);

        return new ClaimsPrincipal(identity);
    }
}

// Sætter "Authorization: Bearer <jwt>" på kald til gatewayen for den indloggede bruger.
// Brug den når I laver nye API-klienter (Car, Booking, Payment) – se Program.cs.
public class BearerTokenHandler : DelegatingHandler
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public BearerTokenHandler(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var token = _httpContextAccessor.HttpContext?.User.FindFirst(AuthApiClient.AccessTokenClaim)?.Value;
        if (!string.IsNullOrEmpty(token))
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);

        return base.SendAsync(request, cancellationToken);
    }
}
