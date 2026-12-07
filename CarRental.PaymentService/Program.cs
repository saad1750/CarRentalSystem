using System.Text;
using CarRental.PaymentService.Data;
using CarRental.PaymentService.Messaging;
using CarRental.PaymentService.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();

// Swagger med "Authorize"-knap: indsæt en JWT fra POST /api/v1/auth/login (User Service).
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

// ---------- Authentication: JWT ----------
// Payment Service udsteder ikke tokens (det gør User Service), men validerer dem selv med
// samme Issuer/Audience/Key. Defense in depth: også selvom gatewayen allerede har tjekket.
var jwt = builder.Configuration.GetSection("Jwt");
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
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt["Key"]!)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1),
            NameClaimType = "name",
            RoleClaimType = "role"
        };
    });
builder.Services.AddAuthorization();

// PostgreSQL via EF Core. Connection string kommer fra "ConnectionStrings:Default".
builder.Services.AddDbContext<PaymentDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Default"),
        npgsql => npgsql.EnableRetryOnFailure()));

// Scoped: én DbContext pr. request.
builder.Services.AddScoped<IPaymentService, CarRental.PaymentService.Services.PaymentService>();

// RabbitMQ: betalingsresultater sendes som events (payment.succeeded / failed / refunded).
builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.AddSingleton<RabbitMqPublisher>();
builder.Services.AddSingleton<IPaymentEventPublisher, RabbitMqPaymentEventPublisher>();

// REST-kald til Booking Service: tjek at bookingen er kundens egen, og at beløbet er
// bookingens pris, før der trækkes penge (se PaymentController).
builder.Services.AddHttpClient<IBookingClient, BookingClient>(client =>
{
    client.BaseAddress = new Uri(builder.Configuration["Services:Booking"] ?? "http://booking-service:8080/");
    client.Timeout = TimeSpan.FromSeconds(5);
});

// Lytter på booking.cancelled og refunderer (saga-kompensation).
builder.Services.AddHostedService<BookingCancelledConsumer>();

var app = builder.Build();

// Opret tabeller (EF Core Migrations) og indsæt testdata (se Data/DatabaseInitializer.cs).
await app.InitializeDatabaseAsync<PaymentDbContext>(PaymentSeedData.SeedAsync);

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

// Rækkefølgen betyder noget: først "hvem er du" (JWT), så "må du".
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.Run();

// Gør Program synlig for integrationstestene (WebApplicationFactory<Program>).
public partial class Program { }
