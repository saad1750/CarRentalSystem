using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace CarRental.BookingService.Services;

// Service-til-service-login: når Booking Service selv skal kalde et beskyttet endpoint
// (fx kundens e-mail hos User Service), er der ingen bruger og dermed ingen brugertoken.
// Så laver Booking Service en kortlivet JWT med rollen "Service", signeret med den samme
// fælles nøgle (Jwt:Key), som alle services i forvejen bruger til at validere tokens.
// Kun endpoints med [Authorize(Roles = "Service")] accepterer den.
public class ServiceTokenFactory
{
    public const string ServiceRole = "Service";
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);

    private readonly string _issuer;
    private readonly string _audience;
    private readonly SymmetricSecurityKey _key;

    public ServiceTokenFactory(IConfiguration configuration)
    {
        var jwt = configuration.GetSection("Jwt");
        _issuer = jwt["Issuer"]!;
        _audience = jwt["Audience"]!;
        _key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt["Key"]!));
    }

    public string CreateToken() => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Issuer = _issuer,
        Audience = _audience,
        Subject = new ClaimsIdentity(new[]
        {
            new Claim("sub", "booking-service"),
            new Claim("name", "Booking Service"),
            new Claim("role", ServiceRole)
        }),
        Expires = DateTime.UtcNow.Add(Lifetime),
        SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.HmacSha256)
    });
}
