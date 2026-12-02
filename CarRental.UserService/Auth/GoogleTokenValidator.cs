using Google.Apis.Auth;

namespace CarRental.UserService.Auth;

// Det vi skal bruge fra et gyldigt Google ID-token.
public record GoogleUserInfo(string Subject, string Email, string FullName);

public interface IGoogleTokenValidator
{
    // Returnerer null hvis tokenet er ugyldigt, udløbet, til en anden app eller
    // emailen ikke er verificeret hos Google.
    Task<GoogleUserInfo?> ValidateAsync(string idToken);
}

// Krav: Google-login via OAuth/OpenID Connect.
// Frontend gennemfører OIDC-flowet med Google og sender ID-tokenet hertil.
// Her tjekkes signatur (Googles offentlige nøgler), udløb og audience (vores ClientId).
public class GoogleTokenValidator : IGoogleTokenValidator
{
    private readonly string? _clientId;
    private readonly ILogger<GoogleTokenValidator> _logger;

    public GoogleTokenValidator(IConfiguration configuration, ILogger<GoogleTokenValidator> logger)
    {
        _clientId = configuration["Google:ClientId"];
        _logger = logger;
    }

    public async Task<GoogleUserInfo?> ValidateAsync(string idToken)
    {
        if (string.IsNullOrWhiteSpace(_clientId))
        {
            _logger.LogWarning("Google-login forsøgt, men Google:ClientId er ikke sat.");
            return null;
        }

        try
        {
            var payload = await GoogleJsonWebSignature.ValidateAsync(idToken,
                new GoogleJsonWebSignature.ValidationSettings { Audience = new[] { _clientId } });

            if (!payload.EmailVerified || string.IsNullOrWhiteSpace(payload.Email))
                return null;

            return new GoogleUserInfo(payload.Subject, payload.Email, payload.Name ?? payload.Email);
        }
        catch (InvalidJwtException ex)
        {
            _logger.LogInformation(ex, "Ugyldigt Google ID-token.");
            return null;
        }
    }
}
