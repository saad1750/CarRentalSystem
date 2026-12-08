using CarRental.BookingService.Data;
using CarRental.BookingService.Messaging;
using CarRental.BookingService.Queries;
using CarRental.BookingService.Services;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
// Swagger med "Authorize"-knap: indsæt en JWT fra POST /api/v1/auth/login (User Service).
builder.Services.AddSwaggerGen(options =>
{
    options.AddSecurityDefinition("Bearer", new Microsoft.OpenApi.Models.OpenApiSecurityScheme
    {
        Type = Microsoft.OpenApi.Models.SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Description = "Indsæt token fra POST /api/v1/auth/login"
    });
    options.AddSecurityRequirement(new Microsoft.OpenApi.Models.OpenApiSecurityRequirement
    {
        {
            new Microsoft.OpenApi.Models.OpenApiSecurityScheme
            {
                Reference = new Microsoft.OpenApi.Models.OpenApiReference
                {
                    Type = Microsoft.OpenApi.Models.ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            Array.Empty<string>()
        }
    });
});

// Adresser hentes fra appsettings.json ("Services:CarService" osv.).
builder.Services.AddHttpClient("CarService", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["Services:CarService"]!);
});

builder.Services.AddHttpClient("UserService", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["Services:UserService"]!);
});

// PostgreSQL via EF Core. Connection string kommer fra "ConnectionStrings:Default".
builder.Services.AddDbContext<BookingDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Default"),
        npgsql => npgsql.EnableRetryOnFailure()));

// Scoped: én DbContext pr. request (og pr. RabbitMQ-besked, se PaymentEventsConsumer).
// CQRS: kommandoer (IBookingService) og forespørgsler (IBookingQueries) er adskilt.
builder.Services.AddScoped<IBookingService, CarRental.BookingService.Services.BookingService>();
// Lukket om søndagen: ingen afhentning eller aflevering (se Services/OpeningHours.cs).
builder.Services.AddSingleton<OpeningHours>();
builder.Services.AddScoped<IBookingQueries, BookingQueries>();
builder.Services.AddSingleton<ICarServiceClient, CarServiceClient>();
// Kortlivede service-tokens til kald, hvor der ikke er en bruger (fx kundens e-mail ved bekræftelse).
builder.Services.AddSingleton<ServiceTokenFactory>();
builder.Services.AddSingleton<IUserServiceClient, UserServiceClient>();

// RabbitMQ: asynkron kommunikation med Payment og Notification Service.
builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.AddSingleton<RabbitMqPublisher>();
builder.Services.AddSingleton<IEventPublisher, RabbitMqEventPublisher>();   // booking.confirmed -> Notification
builder.Services.AddHostedService<PaymentEventsConsumer>();                  // payment.* <- Payment

// Saga: betalingsfrist og genforsøg af kompenserende handlinger (se BookingService).
builder.Services.Configure<SagaOptions>(builder.Configuration.GetSection(SagaOptions.SectionName));
builder.Services.AddHostedService<BookingSagaWorker>();

// ---------- Authentication: JWT ----------
// User Service udsteder tokens; denne service validerer dem med samme Issuer/Audience/Key
// (sektionen "Jwt" i appsettings.json, i Docker/Kubernetes: Jwt__Key).
var jwt = builder.Configuration.GetSection("Jwt");
var jwtKey = jwt["Key"];
if (string.IsNullOrWhiteSpace(jwtKey) || Encoding.UTF8.GetByteCount(jwtKey) < 32)
    throw new InvalidOperationException("Jwt:Key mangler eller er kortere end 32 tegn.");

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false; // behold korte claim-navne: sub, email, name, role
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwt["Issuer"],
            ValidateAudience = true,
            ValidAudience = jwt["Audience"],
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1),
            NameClaimType = "name",
            RoleClaimType = "role"
        };
    });
builder.Services.AddAuthorization();

var app = builder.Build();

// Opret tabeller og indsæt testdata (se Data/DatabaseInitializer.cs).
await app.InitializeDatabaseAsync<BookingDbContext>(BookingSeedData.SeedAsync);

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.Run();