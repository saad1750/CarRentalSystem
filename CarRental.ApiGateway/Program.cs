using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// ---------- JWT-validering ----------
// Gatewayen udsteder ikke tokens (det gør User Service), men tjekker dem med
// samme Issuer/Audience/Key, så ugyldige kald afvises før de når en service.
var jwt = builder.Configuration.GetSection("Jwt");

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwt["Issuer"],
            ValidateAudience = true,
            ValidAudience = jwt["Audience"],
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt["Key"]!)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1),
            NameClaimType = "name",
            RoleClaimType = "role"
        };
    });

// Policies som ruterne i appsettings.json henviser til med "AuthorizationPolicy".
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("authenticated", policy => policy.RequireAuthenticatedUser());
    options.AddPolicy("staff", policy => policy.RequireRole("Admin", "Employee"));
});

// ---------- YARP ----------
// Ruter og clusters (service-adresser) står i "ReverseProxy" i appsettings.json.
// I Docker overskrives adresserne med miljøvariabler (se docker-compose.yml).
builder.Services
    .AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

// Interne service-til-service-endpoints må ikke kaldes udefra via gatewayen.
// (Booking Service kalder dem direkte på User/Car Service.) Literal-segmenter
// vinder over YARP's catch-all-ruter, så disse rammes først.
app.MapMethods("/api/user/{id:int}/eligibility", new[] { "GET" }, () => Results.NotFound());
app.MapMethods("/api/car/{id:int}/reserve", new[] { "POST" }, () => Results.NotFound());
app.MapMethods("/api/car/{id:int}/release", new[] { "POST" }, () => Results.NotFound());
app.MapMethods("/api/v1/users/{id:int}/eligibility", new[] { "GET" }, () => Results.NotFound());
app.MapMethods("/api/v1/users/{id:int}/contact", new[] { "GET" }, () => Results.NotFound());
app.MapMethods("/api/v1/cars/{id:int}/reserve", new[] { "POST" }, () => Results.NotFound());
app.MapMethods("/api/v1/cars/{id:int}/release", new[] { "POST" }, () => Results.NotFound());

// Simpelt health-endpoint, så man kan se at gatewayen kører.
app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "api-gateway" }));

app.MapReverseProxy();

app.Run();
