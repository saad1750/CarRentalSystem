using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using CarRental.PaymentService.Data;
using CarRental.PaymentService.Models;
using CarRental.PaymentService.Services;
using CarRental.Shared.Enums;
using CarRental.Shared.Events;
using CarRental.Shared.Messaging;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using RabbitMQ.Client;
using Testcontainers.RabbitMq;

namespace CarRental.PaymentService.Tests;

// Integrationstest: hele Payment Service startes (WebApplicationFactory) og kaldes via HTTP,
// mod en rigtig PostgreSQL og en rigtig RabbitMQ, som Testcontainers starter i Docker.
// Viser at REST-endpointet, databasen og RabbitMQ virker sammen:
//   HTTP-kald -> betaling gemt i PostgreSQL -> payment.succeeded sendt via RabbitMQ.
// Alle kald sender et gyldigt JWT, ligesom frontend/gateway gør; de sidste tests viser at
// kald uden gyldigt token afvises med 401 (security test af authentication).
// Kræver at Docker Desktop kører.
[TestFixture]
[NonParallelizable]
public class PaymentApiIntegrationTests
{
    private const string Route = "/api/v1/payments";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // Samme værdier som User Service bruger, når den udsteder tokens.
    private const string JwtIssuer = "CarRental.UserService";
    private const string JwtAudience = "CarRental";
    private const string JwtKey = "integration-test-key-mindst-32-tegn-lang!!";

    // Booking Service køres ikke i denne test. I stedet svarer en fake: alle bookinger er "Ok",
    // undtagen dem en test selv sætter til NotFound/WrongAmount/Unavailable.
    private readonly FakeBookingClient _bookings = new();

    private RabbitMqContainer _rabbit = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    private IConnection _rabbitConnection = null!;
    private IChannel _rabbitChannel = null!;
    private string _queue = null!;

    // Hver test bruger sit eget booking-id, så testene ikke påvirker hinanden.
    private static int _nextBookingId = 1000;
    private static int NewBookingId() => Interlocked.Increment(ref _nextBookingId);

    [OneTimeSetUp]
    public async Task StartContainersAndService()
    {
        // PostgreSQL er den fælles container for testprojektet (se TestDatabase); RabbitMQ startes her.
        _rabbit = new RabbitMqBuilder().WithImage("rabbitmq:3.13-alpine").Build();
        await _rabbit.StartAsync();

        // Payment Service startes med indstillinger, der peger på test-containerne
        // i stedet for appsettings.json / docker-compose.
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", TestDatabase.ConnectionString);
            builder.UseSetting("Database:SeedTestData", "false");
            builder.UseSetting("RabbitMQ:Host", _rabbit.Hostname);
            builder.UseSetting("RabbitMQ:Port", _rabbit.GetMappedPublicPort(5672).ToString());
            builder.UseSetting("RabbitMQ:Username", RabbitMqBuilder.DefaultUsername);
            builder.UseSetting("RabbitMQ:Password", RabbitMqBuilder.DefaultPassword);
            builder.UseSetting("Jwt:Issuer", JwtIssuer);
            builder.UseSetting("Jwt:Audience", JwtAudience);
            builder.UseSetting("Jwt:Key", JwtKey);
            builder.ConfigureTestServices(services => services.AddSingleton<IBookingClient>(_bookings));
        });
        _client = _factory.CreateClient(); // starter servicen og kører migrations
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateToken(JwtKey, DateTime.UtcNow.AddMinutes(30)));

        // Testen lytter selv på RabbitMQ, ligesom Booking Service ville gøre.
        var connectionFactory = new ConnectionFactory { Uri = new Uri(_rabbit.GetConnectionString()) };
        _rabbitConnection = await connectionFactory.CreateConnectionAsync();
        _rabbitChannel = await _rabbitConnection.CreateChannelAsync();
        await _rabbitChannel.ExchangeDeclareAsync(MessagingTopology.EventsExchange, ExchangeType.Topic,
            durable: true, autoDelete: false);
    }

    [OneTimeTearDown]
    public async Task StopAll()
    {
        // RabbitMQ.Client kaster AlreadyClosedException, hvis forbindelsen allerede er lukket.
        // Det er ikke en testfejl, så oprydningen ignorerer det og fortsætter.
        await IgnoreAlreadyClosedAsync(() => _rabbitChannel.CloseAsync());
        await IgnoreAlreadyClosedAsync(() => _rabbitConnection.CloseAsync());
        await IgnoreAlreadyClosedAsync(() => _rabbitChannel.DisposeAsync().AsTask());
        await IgnoreAlreadyClosedAsync(() => _rabbitConnection.DisposeAsync().AsTask());
        _client.Dispose();
        await _factory.DisposeAsync();
        await _rabbit.DisposeAsync();
    }

    private static async Task IgnoreAlreadyClosedAsync(Func<Task> close)
    {
        try { await close(); }
        catch (RabbitMQ.Client.Exceptions.AlreadyClosedException) { }
    }

    // Ny, tom kø pr. test, bundet til payment.succeeded.
    [SetUp]
    public async Task CreateQueue()
    {
        var declared = await _rabbitChannel.QueueDeclareAsync(queue: "", durable: false, exclusive: true, autoDelete: true);
        _queue = declared.QueueName;
        await _rabbitChannel.QueueBindAsync(_queue, MessagingTopology.EventsExchange,
            MessagingTopology.RoutingKeys.PaymentSucceeded);
    }

    [TearDown]
    public async Task DeleteQueue()
    {
        // Køen er exclusive/autoDelete, så den forsvinder også af sig selv.
        if (_rabbitChannel.IsOpen)
            await IgnoreAlreadyClosedAsync(() => _rabbitChannel.QueueDeleteAsync(_queue));
    }

    [Test]
    public async Task Post_ValidPayment_Returns200_SavesInDatabase_AndPublishesEvent()
    {
        var bookingId = NewBookingId();

        var response = await _client.PostAsJsonAsync(Route, new { bookingId, amount = 1499.50m });

        // REST: rigtigt svar
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var payment = await response.Content.ReadFromJsonAsync<Payment>(Json);
        Assert.That(payment, Is.Not.Null);
        Assert.That(payment!.BookingId, Is.EqualTo(bookingId));
        Assert.That(payment.Status, Is.EqualTo(PaymentStatus.Succeeded));

        // Database: betalingen ligger i PostgreSQL
        var rows = await PaymentsInDatabaseAsync(bookingId);
        Assert.That(rows, Has.Count.EqualTo(1));
        Assert.That(rows[0].Id, Is.EqualTo(payment.Id));
        Assert.That(rows[0].Amount, Is.EqualTo(1499.50m));
        Assert.That(rows[0].Status, Is.EqualTo(PaymentStatus.Succeeded));

        // RabbitMQ: payment.succeeded er sendt med de rigtige data
        var evt = await ReceiveEventAsync();
        Assert.That(evt, Is.Not.Null, "Expected a payment.succeeded message in RabbitMQ.");
        Assert.That(evt!.BookingId, Is.EqualTo(bookingId));
        Assert.That(evt.PaymentId, Is.EqualTo(payment.Id));
        Assert.That(evt.Amount, Is.EqualTo(1499.50m));
    }

    [Test]
    public async Task Post_SameIdempotencyKeyTwice_ReturnsSamePayment_OneRow_OneEvent()
    {
        var bookingId = NewBookingId();
        var key = Guid.NewGuid().ToString();

        var first = await PostWithKeyAsync(bookingId, 500m, key);
        var second = await PostWithKeyAsync(bookingId, 500m, key);

        Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var firstPayment = await first.Content.ReadFromJsonAsync<Payment>(Json);
        var secondPayment = await second.Content.ReadFromJsonAsync<Payment>(Json);
        Assert.That(secondPayment!.Id, Is.EqualTo(firstPayment!.Id));

        Assert.That(await PaymentsInDatabaseAsync(bookingId), Has.Count.EqualTo(1));

        Assert.That(await ReceiveEventAsync(), Is.Not.Null, "Expected one payment.succeeded message.");
        Assert.That(await ReceiveEventAsync(TimeSpan.FromSeconds(2)), Is.Null, "The payment must only be published once.");
    }

    [Test]
    public async Task Post_PaidBookingWithNewKey_IsNotChargedAgain()
    {
        var bookingId = NewBookingId();

        var first = await PostWithKeyAsync(bookingId, 800m, Guid.NewGuid().ToString());
        var second = await PostWithKeyAsync(bookingId, 800m, Guid.NewGuid().ToString());

        var firstPayment = await first.Content.ReadFromJsonAsync<Payment>(Json);
        var secondPayment = await second.Content.ReadFromJsonAsync<Payment>(Json);
        Assert.That(secondPayment!.Id, Is.EqualTo(firstPayment!.Id));
        Assert.That(await PaymentsInDatabaseAsync(bookingId), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Post_SameKeyDifferentAmount_Returns422()
    {
        var bookingId = NewBookingId();
        var key = Guid.NewGuid().ToString();

        await PostWithKeyAsync(bookingId, 300m, key);
        var response = await PostWithKeyAsync(bookingId, 999m, key);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity));
        Assert.That(await PaymentsInDatabaseAsync(bookingId), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Post_AmountZero_Returns400_AndNothingIsSaved()
    {
        var bookingId = NewBookingId();

        var response = await _client.PostAsJsonAsync(Route, new { bookingId, amount = 0m });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await PaymentsInDatabaseAsync(bookingId), Is.Empty);
        Assert.That(await ReceiveEventAsync(TimeSpan.FromSeconds(2)), Is.Null);
    }

    [Test]
    public async Task Get_AfterPayment_ReturnsThePayment()
    {
        var bookingId = NewBookingId();
        await _client.PostAsJsonAsync(Route, new { bookingId, amount = 250m });

        var response = await _client.GetAsync($"{Route}/booking/{bookingId}");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var payment = await response.Content.ReadFromJsonAsync<Payment>(Json);
        Assert.That(payment!.BookingId, Is.EqualTo(bookingId));
        Assert.That(payment.Amount, Is.EqualTo(250m));
    }

    [Test]
    public async Task Get_UnknownBooking_Returns404()
    {
        var response = await _client.GetAsync($"{Route}/booking/9999");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Post_DeprecatedRoute_StillWorks()
    {
        var response = await _client.PostAsJsonAsync("/api/payment", new { bookingId = NewBookingId(), amount = 100m });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    // ---------- Security: beløbet tjekkes mod Booking Service ----------

    [Test]
    public async Task Post_AmountNotMatchingBookingPrice_Returns400_AndNothingIsSaved()
    {
        var bookingId = NewBookingId();
        _bookings.Answers[bookingId] = BookingCheck.WrongAmount; // fx 1 kr. i stedet for 1.197 kr.

        var response = await _client.PostAsJsonAsync(Route, new { bookingId, amount = 1m });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await PaymentsInDatabaseAsync(bookingId), Is.Empty);
        Assert.That(await ReceiveEventAsync(TimeSpan.FromSeconds(2)), Is.Null);
    }

    [Test]
    public async Task Post_OtherCustomersBooking_Returns404_AndNothingIsSaved()
    {
        var bookingId = NewBookingId();
        _bookings.Answers[bookingId] = BookingCheck.NotFound;

        var response = await _client.PostAsJsonAsync(Route, new { bookingId, amount = 500m });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(await PaymentsInDatabaseAsync(bookingId), Is.Empty);
    }

    [Test]
    public async Task Post_BookingServiceDown_Returns503_AndNothingIsSaved()
    {
        var bookingId = NewBookingId();
        _bookings.Answers[bookingId] = BookingCheck.Unavailable;

        var response = await _client.PostAsJsonAsync(Route, new { bookingId, amount = 500m });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
        Assert.That(await PaymentsInDatabaseAsync(bookingId), Is.Empty);
    }

    // ---------- Security: en kunde kan kun se betalingen for sine egne bookinger ----------

    [Test]
    public async Task Get_OtherCustomersBooking_Returns404()
    {
        var bookingId = NewBookingId();
        await _client.PostAsJsonAsync(Route, new { bookingId, amount = 300m });
        _bookings.Answers[bookingId] = BookingCheck.NotFound; // bookingen tilhører en anden kunde

        var response = await _client.GetAsync($"{Route}/booking/{bookingId}");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Get_BookingServiceDown_Returns503()
    {
        var bookingId = NewBookingId();
        await _client.PostAsJsonAsync(Route, new { bookingId, amount = 300m });
        _bookings.Answers[bookingId] = BookingCheck.Unavailable;

        var response = await _client.GetAsync($"{Route}/booking/{bookingId}");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
    }

    [Test]
    public async Task Get_AsEmployee_CanSeeAnyCustomersPayment()
    {
        var bookingId = NewBookingId();
        await _client.PostAsJsonAsync(Route, new { bookingId, amount = 300m });
        _bookings.Answers[bookingId] = BookingCheck.NotFound; // ikke medarbejderens egen booking

        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Route}/booking/{bookingId}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",
            CreateToken(JwtKey, DateTime.UtcNow.AddMinutes(30), role: "Employee"));
        var response = await _client.SendAsync(request);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    // ---------- Betalingsstatus for personalets overblik ----------

    [Test]
    public async Task GetByBookings_AsEmployee_ReturnsLatestPaymentPerBooking()
    {
        var bookingId = NewBookingId();
        await _client.PostAsJsonAsync(Route, new { bookingId, amount = 650m });

        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Route}?bookingId={bookingId}&bookingId=999999");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",
            CreateToken(JwtKey, DateTime.UtcNow.AddMinutes(30), role: "Employee"));
        var response = await _client.SendAsync(request);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var payments = await response.Content.ReadFromJsonAsync<List<Payment>>(Json);
        Assert.That(payments!.Select(p => p.BookingId), Is.EqualTo(new[] { bookingId }));
    }

    [Test]
    public async Task GetByBookings_AsCustomer_Returns403()
    {
        // _client sender et kunde-token.
        var response = await _client.GetAsync($"{Route}?bookingId=1");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    // ---------- Security: authentication (JWT) ----------

    [Test]
    public async Task Post_WithoutToken_Returns401_AndNothingIsSaved()
    {
        var bookingId = NewBookingId();
        using var anonymous = _factory.CreateClient(); // ingen Authorization-header

        var response = await anonymous.PostAsJsonAsync(Route, new { bookingId, amount = 100m });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(await PaymentsInDatabaseAsync(bookingId), Is.Empty);
    }

    [Test]
    public async Task Get_WithoutToken_Returns401()
    {
        using var anonymous = _factory.CreateClient();

        var response = await anonymous.GetAsync($"{Route}/booking/1");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task Post_TokenSignedWithWrongKey_Returns401()
    {
        var response = await PostWithTokenAsync(
            CreateToken("en-helt-anden-noegle-som-ikke-er-vores-123!!", DateTime.UtcNow.AddMinutes(30)));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task Post_ExpiredToken_Returns401()
    {
        var response = await PostWithTokenAsync(CreateToken(JwtKey, DateTime.UtcNow.AddMinutes(-10)));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    // ---------- Hjælpemetoder ----------

    // Laver et token på samme måde som User Service (JwtTokenService).
    private static string CreateToken(string key, DateTime expires, string role = "Customer")
    {
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = JwtIssuer,
            Audience = JwtAudience,
            NotBefore = expires.AddHours(-1),
            IssuedAt = expires.AddHours(-1),
            Expires = expires,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256),
            Subject = new ClaimsIdentity(new[]
            {
                new Claim(JwtRegisteredClaimNames.Sub, "1"),
                new Claim("name", "Test Kunde"),
                new Claim("role", role)
            })
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    private Task<HttpResponseMessage> PostWithTokenAsync(string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Route)
        {
            Content = JsonContent.Create(new { bookingId = NewBookingId(), amount = 100m })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return _client.SendAsync(request);
    }

    private Task<HttpResponseMessage> PostWithKeyAsync(int bookingId, decimal amount, string key)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Route)
        {
            Content = JsonContent.Create(new { bookingId, amount })
        };
        request.Headers.Add("Idempotency-Key", key);
        return _client.SendAsync(request);
    }

    // Læser direkte fra databasen (ikke via API'et), så vi ser hvad der faktisk er gemt.
    private async Task<List<Payment>> PaymentsInDatabaseAsync(int bookingId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        return await db.Payments.AsNoTracking().Where(p => p.BookingId == bookingId).ToListAsync();
    }

    // Venter på næste payment.succeeded-besked i testens kø. Returnerer null hvis ingen kommer.
    private async Task<PaymentSucceededEvent?> ReceiveEventAsync(TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(10));
        while (DateTime.UtcNow < deadline)
        {
            var message = await _rabbitChannel.BasicGetAsync(_queue, autoAck: true);
            if (message is not null)
                return JsonSerializer.Deserialize<PaymentSucceededEvent>(message.Body.Span, Json);

            await Task.Delay(200);
        }
        return null;
    }
}

// Erstatter det rigtige REST-kald til Booking Service i integrationstestene.
public class FakeBookingClient : IBookingClient
{
    public System.Collections.Concurrent.ConcurrentDictionary<int, BookingCheck> Answers { get; } = new();

    public Task<BookingCheck> CheckAsync(int bookingId, decimal amount, string customerId, string? authorization,
        CancellationToken ct = default) =>
        Task.FromResult(Answers.TryGetValue(bookingId, out var answer) ? answer : BookingCheck.Ok);

    // Ejerskab: kun NotFound og Unavailable betyder noget her. WrongAmount er stadig kundens egen booking.
    public Task<BookingCheck> CheckOwnerAsync(int bookingId, string customerId, string? authorization,
        CancellationToken ct = default) =>
        Task.FromResult(Answers.TryGetValue(bookingId, out var answer) && answer != BookingCheck.WrongAmount
            ? answer
            : BookingCheck.Ok);
}
