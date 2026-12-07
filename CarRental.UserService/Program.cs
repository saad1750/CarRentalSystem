using CarRental.UserService.Auth;
using CarRental.UserService.Data;
using CarRental.UserService.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);

// Registrerer controllers (AuthController, UserController).
builder.Services.AddControllers();

// Lader Swagger læse endpoint-info fra controllerne.
builder.Services.AddEndpointsApiExplorer();

// Swagger med "Authorize"-knap, så man kan indsætte en JWT og teste beskyttede endpoints.
builder.Services.AddSwaggerGen(options =>
{
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Description = "Indsæt token fra POST /api/v1/auth/login"
    });
    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" } },
            Array.Empty<string>()
        }
    });
});

// PostgreSQL via EF Core. Connection string kommer fra "ConnectionStrings:Default"
// (appsettings.json lokalt, miljøvariablen ConnectionStrings__Default i Docker).
builder.Services.AddDbContext<UserDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Default"),
        npgsql => npgsql.EnableRetryOnFailure()));

// Scoped: én DbContext pr. request.
builder.Services.AddScoped<IUserService, UserService>();

// Beskyttelse mod at gætte kodeord: tæller forkerte login-forsøg pr. email (se Services/LoginThrottle.cs).
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ILoginThrottle, LoginThrottle>();

// ---------- Authentication: JWT ----------
// Krav: login med roller. User Service udsteder tokens (JwtTokenService) og validerer dem selv.
var jwtSection = builder.Configuration.GetSection(JwtOptions.SectionName);
builder.Services.Configure<JwtOptions>(jwtSection);
var jwtOptions = jwtSection.Get<JwtOptions>() ?? new JwtOptions();

builder.Services.AddSingleton<ITokenService, JwtTokenService>();
builder.Services.AddSingleton<IGoogleTokenValidator, GoogleTokenValidator>();

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false; // behold korte claim-navne: sub, email, name, role
        options.TokenValidationParameters = JwtTokenService.CreateValidationParameters(jwtOptions);
    });

builder.Services.AddAuthorization();

var app = builder.Build();

// Opret tabeller og indsæt testdata (se Data/DatabaseInitializer.cs).
await app.InitializeDatabaseAsync<UserDbContext>(UserSeedData.SeedAsync);

// Swagger UI vises kun i Development.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

// Rækkefølgen betyder noget: først "hvem er du" (JWT), så "må du" (roller).
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.Run();
