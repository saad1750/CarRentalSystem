namespace CarRental.UserService.Auth;

// Læses fra "Jwt"-sektionen i appsettings.json (i Docker: Jwt__Key osv.).
// Samme Issuer/Audience/Key skal bruges af API Gateway, så den kan validere tokens.
public class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Issuer { get; set; } = "CarRental.UserService";
    public string Audience { get; set; } = "CarRental";

    // HMAC-SHA256-nøgle – mindst 32 tegn. Sættes via .env (JWT_KEY) uden for udvikling.
    public string Key { get; set; } = string.Empty;

    public int ExpiresMinutes { get; set; } = 60;
}
