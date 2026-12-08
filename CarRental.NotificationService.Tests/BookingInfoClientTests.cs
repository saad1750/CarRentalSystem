using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Text;
using CarRental.NotificationService.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace CarRental.NotificationService.Tests;

// Opslag i User Service og Car Service – HTTP er erstattet af en stub, så testen ikke kræver de andre services.
[TestFixture]
public class BookingInfoClientTests
{
    private const string JwtKey = "test-key-som-er-mindst-32-tegn-lang!!";

    private static BookingInfoClient CreateSut(StubHandler handler, string? userServiceUrl = "http://user-service:8080/") =>
        new(new StubFactory(handler),
            Options.Create(new ServiceUrlOptions { UserService = userServiceUrl, CarService = "http://car-service:8080/" }),
            Options.Create(new JwtOptions { Key = JwtKey }),
            NullLogger<BookingInfoClient>.Instance);

    [Test]
    public async Task GetCustomer_SendsValidServiceToken_AndReturnsNameAndEmail()
    {
        var handler = new StubHandler(HttpStatusCode.OK, """{"id":2,"fullName":"Mette Hansen","email":"mette@test.dk"}""");

        var customer = await CreateSut(handler).GetCustomerAsync(2);

        Assert.That(customer, Is.EqualTo(new CustomerContact("Mette Hansen", "mette@test.dk")));
        Assert.That(handler.LastUri, Is.EqualTo(new Uri("http://user-service:8080/api/v1/users/2/contact")));
        Assert.That(handler.LastAuthorization?.Scheme, Is.EqualTo("Bearer"));

        // Tokenet skal kunne valideres af User Service: samme nøgle, issuer og audience, og rollen Service.
        var principal = new JwtSecurityTokenHandler { MapInboundClaims = false }.ValidateToken(
            handler.LastAuthorization!.Parameter,
            new TokenValidationParameters
            {
                ValidIssuer = "CarRental.UserService",
                ValidAudience = "CarRental",
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(JwtKey))
            },
            out var validated);

        Assert.That(principal.FindFirst("role")?.Value, Is.EqualTo("Service"));
        Assert.That(validated.ValidTo, Is.LessThanOrEqualTo(DateTime.UtcNow.AddMinutes(3)));
    }

    [Test]
    public async Task GetCustomer_UserServiceAnswers403_ReturnsNull()
    {
        var customer = await CreateSut(new StubHandler(HttpStatusCode.Forbidden, "")).GetCustomerAsync(2);

        Assert.That(customer, Is.Null);
    }

    [Test]
    public async Task GetCustomer_UserServiceNotConfigured_ReturnsNull_WithoutCall()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "{}");

        var customer = await CreateSut(handler, userServiceUrl: null).GetCustomerAsync(2);

        Assert.That(customer, Is.Null);
        Assert.That(handler.LastUri, Is.Null);
    }

    [Test]
    public async Task GetCarName_ReturnsDisplayName()
    {
        var handler = new StubHandler(HttpStatusCode.OK, """{"id":7,"displayName":"BMW 5 Series"}""");

        var name = await CreateSut(handler).GetCarNameAsync(7);

        Assert.That(name, Is.EqualTo("BMW 5 Series"));
        Assert.That(handler.LastUri, Is.EqualTo(new Uri("http://car-service:8080/api/v1/cars/7")));
    }

    private sealed class StubHandler(HttpStatusCode status, string json) : HttpMessageHandler
    {
        public Uri? LastUri { get; private set; }
        public System.Net.Http.Headers.AuthenticationHeaderValue? LastAuthorization { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastUri = request.RequestUri;
            LastAuthorization = request.Headers.Authorization;
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        }
    }

    private sealed class StubFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
