using CarRental.CarService.Ai;
using CarRental.CarService.Data;
using CarRental.CarService.GraphQL;
using CarRental.CarService.ReadModel;
using CarRental.CarService.Services;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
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

// PostgreSQL via EF Core. Connection string kommer fra "ConnectionStrings:Default".
// Factory, fordi GraphQL-queries kan køre parallelt og hver skal have sin egen DbContext.
builder.Services.AddDbContextFactory<CarDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Default"),
        npgsql => npgsql.EnableRetryOnFailure()));

// Scoped DbContext til command-siden (REST): én DbContext pr. request.
builder.Services.AddScoped(sp => sp.GetRequiredService<IDbContextFactory<CarDbContext>>().CreateDbContext());

// CQRS: command-side (skriv) og query-side (læs) er adskilte services.
builder.Services.AddScoped<ICarService, CarService>();
builder.Services.AddScoped<ICarQueryService, CarQueryService>();

// AI: Ollama (lokal LLM i Docker/Kubernetes) via REST, med regelbaseret fallback.
builder.Services.Configure<OllamaOptions>(builder.Configuration.GetSection(OllamaOptions.SectionName));
builder.Services.AddHttpClient<ILlmClient, OllamaClient>((sp, http) =>
{
    var options = sp.GetRequiredService<IOptions<OllamaOptions>>().Value;
    http.BaseAddress = new Uri(options.BaseUrl.TrimEnd('/') + "/");
    http.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
});
// Caching: AI-svar gemmes i hukommelsen i 10 min (se CachedCarRecommendationService).
builder.Services.AddMemoryCache();
builder.Services.AddScoped<CarRecommendationService>();
builder.Services.AddScoped<ICarRecommendationService>(sp => new CachedCarRecommendationService(
    sp.GetRequiredService<CarRecommendationService>(),
    sp.GetRequiredService<ICarQueryService>(),
    sp.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>(),
    sp.GetRequiredService<ILogger<CachedCarRecommendationService>>()));

// GraphQL (HotChocolate): læse-API'et til frontenden. Endpoint: /graphql
builder.Services
    .AddGraphQLServer()
    .AddQueryType<CarQueries>()
    // HotChocolate afbryder ellers queries efter 30 sek. AI-kaldet har sin egen timeout
    // (Ollama:TimeoutSeconds) med fallback, så GraphQL skal give det tid nok til at nå dertil.
    .ModifyRequestOptions(o => o.ExecutionTimeout =
        TimeSpan.FromSeconds(builder.Configuration.GetValue("Ollama:TimeoutSeconds", 60) + 15));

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
await app.InitializeDatabaseAsync<CarDbContext>(CarSeedData.SeedAsync);

// Genopbyg read-modellen fra write-modellen, så den altid starter i sync.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<CarDbContext>();
    await CarListingProjector.RebuildAsync(db);
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapGraphQL(); // /graphql (åben: søgning og anbefalinger kræver ikke login)
app.Run();
