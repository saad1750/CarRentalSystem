using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CarRental.Shared.Enums;

namespace CarRental.SystemTests;

// Systemtest: hele systemet kører i containere (docker compose), og testen taler
// med det udefra via HTTP, præcis som en rigtig klient.
//
// Flowet der testes (alle 5 services + RabbitMQ):
//   1. Booking Service opretter en booking   -> spørger User (REST) og Car (REST)
//   2. Kunden logger ind (User Service, JWT) og betaler hos Payment Service
//                                            -> sender "payment.succeeded" på RabbitMQ
//   3. Booking Service lytter                 -> bekræfter bookingen, sender "booking.confirmed"
//   4. Notification Service lytter            -> sender email/SMS (ack'er beskeden)
//
// Kør lokalt:  docker compose up -d --build   og derefter testene.
// Booking og Payment kræver JWT, så testene logger ind via User Service og sender tokenet med.
// Kører systemet ikke, springes testene over (Ignore) — undtagen i CI, hvor
// SYSTEM_TESTS_REQUIRED=true får dem til at fejle i stedet.
[TestFixture]
[Category("System")]
public class BookingFlowSystemTests
{
    private static readonly string UserUrl = Env("USER_SERVICE_URL", "http://localhost:6001");
    private static readonly string CarUrl = Env("CAR_SERVICE_URL", "http://localhost:6002");
    private static readonly string BookingUrl = Env("BOOKING_SERVICE_URL", "http://localhost:6003");
    private static readonly string PaymentUrl = Env("PAYMENT_SERVICE_URL", "http://localhost:6005");
    private static readonly string RabbitApiUrl = Env("RABBITMQ_API_URL", "http://localhost:15672");
    private static readonly string RabbitUser = Env("RABBITMQ_USER", "carrental");
    private static readonly string RabbitPassword = Env("RABBITMQ_PASSWORD", "skift-mig");

    private const string NotificationQueue = "notification-service.booking-confirmed";

    // Mette Hansen (testdata i User Service): 21+ og gyldigt kørekort. Alle testbrugere har kodeordet Test123!
    private const int EligibleCustomerId = 2;
    private const string EligibleCustomerEmail = "mette@test.dk";
    private const string TestPassword = "Test123!";
    // Emil Poulsen (testdata i User Service): under 21.
    private const int UnderageCustomerId = 9;
    // Admin må oprette bookinger på vegne af alle kunder.
    private const string AdminEmail = "admin@carrental.dk";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };

    [OneTimeSetUp]
    public async Task WaitForSystem()
    {
        var required = Environment.GetEnvironmentVariable("SYSTEM_TESTS_REQUIRED") == "true";

        // Services starter, opretter tabeller og indsætter testdata, når containerne starter.
        // I CI ventes op til 2 minutter, lokalt kun kort.
        var waitFor = required ? TimeSpan.FromMinutes(2) : TimeSpan.FromSeconds(3);
        var ready = await WaitUntilAsync(async () =>
            await IsUpAsync($"{CarUrl}/api/car/search") &&
            await IsUpAsync($"{UserUrl}/api/v1/users/1/eligibility") &&
            await IsUpAsync($"{BookingUrl}/api/v1/bookings/history/1") &&
            await IsUpAsync($"{PaymentUrl}/api/v1/payments/booking/1") &&
            await GetNotificationQueueAsync() is { Consumers: > 0 }, waitFor);

        if (ready)
            return;

        const string message = "Systemet kører ikke. Start det med 'docker compose up -d --build'.";
        if (required)
            Assert.Fail(message);
        Assert.Ignore(message);
    }

    [OneTimeTearDown]
    public void Dispose() => _http.Dispose();

    [Test]
    public async Task PaidBooking_IsConfirmedViaRabbitMq_AndNotificationIsSent()
    {
        // Find en ledig bil via Car Service.
        var cars = await _http.GetFromJsonAsync<List<CarDto>>($"{CarUrl}/api/car/search", Json);
        Assume.That(cars, Is.Not.Empty, "Ingen ledige biler tilbage — nulstil med 'docker compose down -v'");
        var car = cars![0];

        // Log ind som kunden (User Service udsteder JWT). Booking og Payment kræver login.
        var token = await LoginAsync(EligibleCustomerEmail, TestPassword);

        // 1. Opret booking (Booking -> User + Car via REST).
        var start = OpenPeriodStart(DateTime.UtcNow.Date.AddDays(Random.Shared.Next(60, 300)), days: 2);
        var bookingResponse = await SendAsync(HttpMethod.Post, $"{BookingUrl}/api/v1/bookings", token,
            new { customerId = EligibleCustomerId, carId = car.Id, startDate = start, endDate = start.AddDays(2) });

        Assert.That(bookingResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), await bookingResponse.Content.ReadAsStringAsync());
        var booking = (await bookingResponse.Content.ReadFromJsonAsync<BookingDto>(Json))!;
        Assert.That(booking.Status, Is.EqualTo(BookingStatus.Pending));

        // Bilen er reserveret hos Car Service (Booking -> Car).
        var availability = await _http.PostAsJsonAsync($"{CarUrl}/api/car/availability",
            new { carId = car.Id, startDate = start, endDate = start.AddDays(2) }, Json);
        var availabilityDto = (await availability.Content.ReadFromJsonAsync<AvailabilityDto>(Json))!;
        Assert.That(availabilityDto.IsAvailable, Is.False, "Bilen skal være reserveret efter bookingen");

        var notificationsBefore = (await GetNotificationQueueAsync())?.Acked ?? 0;

        // 2. Betal (Payment -> RabbitMQ "payment.succeeded"). Samme token sendes med som Bearer.
        var paymentResponse = await SendAsync(HttpMethod.Post, $"{PaymentUrl}/api/v1/payments", token,
            new { bookingId = booking.Id, amount = booking.TotalPrice });
        Assert.That(paymentResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), await paymentResponse.Content.ReadAsStringAsync());

        // 3. Booking Service har modtaget eventet og bekræftet bookingen.
        var confirmed = await WaitUntilAsync(async () =>
        {
            var historyResponse = await SendAsync(HttpMethod.Get,
                $"{BookingUrl}/api/v1/bookings/history/{EligibleCustomerId}", token);
            var history = await historyResponse.Content.ReadFromJsonAsync<List<BookingDto>>(Json);
            return history!.Any(b => b.Id == booking.Id && b.Status == BookingStatus.Confirmed);
        }, Timeout);
        Assert.That(confirmed, Is.True, "Booking Service bekræftede ikke bookingen efter payment.succeeded");

        // 4. Notification Service har modtaget og ack'et "booking.confirmed".
        var notified = await WaitUntilAsync(async () =>
            (await GetNotificationQueueAsync())?.Acked > notificationsBefore, Timeout);
        Assert.That(notified, Is.True, "Notification Service modtog ikke booking.confirmed");
    }

    [Test]
    public async Task UnderageCustomer_IsRejected_ByUserServiceThroughBookingService()
    {
        // Booking -> User via REST: krav om 21+.
        var cars = await _http.GetFromJsonAsync<List<CarDto>>($"{CarUrl}/api/car/search", Json);
        Assume.That(cars, Is.Not.Empty);

        // Admin booker på vegne af kunden, så det er alderskravet (ikke adgangen), der testes.
        var adminToken = await LoginAsync(AdminEmail, TestPassword);
        var start = OpenPeriodStart(DateTime.UtcNow.Date.AddDays(30), days: 1);
        var response = await SendAsync(HttpMethod.Post, $"{BookingUrl}/api/v1/bookings", adminToken,
            new { customerId = UnderageCustomerId, carId = cars![0].Id, startDate = start, endDate = start.AddDays(1) });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    // ---------- Sikkerhed: JWT (401) og roller (403) i de kørende containere ----------

    [Test]
    public async Task Booking_WithoutToken_Returns401()
    {
        var response = await _http.PostAsJsonAsync($"{BookingUrl}/api/v1/bookings",
            new { customerId = EligibleCustomerId, carId = 1, startDate = DateTime.UtcNow.AddDays(30), endDate = DateTime.UtcNow.AddDays(31) }, Json);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task Customer_CannotSeeAnotherCustomersBookings_Returns403()
    {
        var token = await LoginAsync(EligibleCustomerEmail, TestPassword); // kunde 2

        var response = await SendAsync(HttpMethod.Get, $"{BookingUrl}/api/v1/bookings/history/1", token);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    [Test]
    public async Task Customer_CannotAddCar_Returns403()
    {
        var token = await LoginAsync(EligibleCustomerEmail, TestPassword); // rolle Customer, ikke Admin

        var response = await SendAsync(HttpMethod.Post, $"{CarUrl}/api/v1/cars", token,
            new { make = "Test", model = "Test", type = 0, passengerCapacity = 4, pricePerDay = 100m, location = "København" });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    [Test]
    public async Task StaffOverview_EmployeeGetsPagedList_CustomerGets403()
    {
        var employeeToken = await LoginAsync("employee@carrental.dk", TestPassword);
        var customerToken = await LoginAsync(EligibleCustomerEmail, TestPassword);

        var staff = await SendAsync(HttpMethod.Get, $"{BookingUrl}/api/v1/bookings?view=all&page=1&pageSize=5", employeeToken);
        Assert.That(staff.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(staff.Headers.Contains("X-Total-Count"), Is.True);
        var page = await staff.Content.ReadFromJsonAsync<List<BookingDto>>(Json);
        Assert.That(page, Has.Count.LessThanOrEqualTo(5));

        var customer = await SendAsync(HttpMethod.Get, $"{BookingUrl}/api/v1/bookings", customerToken);
        Assert.That(customer.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    [Test]
    public async Task Customer_CannotCancelAnotherCustomersBooking_Returns403()
    {
        var token = await LoginAsync(EligibleCustomerEmail, TestPassword); // kunde 2

        // Booking 8 tilhører kunde 6 (testdata).
        var response = await SendAsync(HttpMethod.Post, $"{BookingUrl}/api/v1/bookings/8/cancel", token);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    [TestCase(EligibleCustomerEmail)]
    [TestCase("employee@carrental.dk")]
    public async Task OnlyAdmin_CanCreateEmployees_OthersGet403(string email)
    {
        var token = await LoginAsync(email, TestPassword);

        var response = await SendAsync(HttpMethod.Post, $"{UserUrl}/api/v1/users/employees", token,
            new { fullName = "Ny Medarbejder", email = $"ny-{Guid.NewGuid():N}@carrental.dk", password = "Secret123!" });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    [Test]
    public async Task Admin_CreatesEmployee_WhoCanLogIn_AndEmailMustBeUnique()
    {
        var adminToken = await LoginAsync(AdminEmail, TestPassword);
        var email = $"medarbejder-{Guid.NewGuid():N}@carrental.dk";
        var body = new { fullName = "Ny Medarbejder", email, password = "Secret123!" };

        var created = await SendAsync(HttpMethod.Post, $"{UserUrl}/api/v1/users/employees", adminToken, body);
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created), await created.Content.ReadAsStringAsync());

        var again = await SendAsync(HttpMethod.Post, $"{UserUrl}/api/v1/users/employees", adminToken, body);
        Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));

        // Den nye medarbejder kan logge ind og får rollen Employee.
        var login = await _http.PostAsJsonAsync($"{UserUrl}/api/v1/auth/login", new { email, password = "Secret123!" }, Json);
        Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await login.Content.ReadAsStringAsync(), Does.Contain("\"Employee\""));
    }

    // ---------- Security: kodeord, kørekort og gætteri ----------

    [Test]
    public async Task Login_FiveWrongPasswords_ThenBlockedWith429()
    {
        // Ny email pr. kørsel, så testen ikke låser en rigtig testbruger.
        var email = $"gaet-{Guid.NewGuid():N}@test.dk";

        for (var i = 0; i < 5; i++)
        {
            var wrong = await _http.PostAsJsonAsync($"{UserUrl}/api/v1/auth/login", new { email, password = "Forkert123!" }, Json);
            Assert.That(wrong.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        }

        var blocked = await _http.PostAsJsonAsync($"{UserUrl}/api/v1/auth/login", new { email, password = "Forkert123!" }, Json);
        Assert.That(blocked.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
        Assert.That(blocked.Headers.RetryAfter, Is.Not.Null);
    }

    [TestCase("12345678", "12345678")]       // almindeligt kodeord
    [TestCase("kort1!", "12345678")]          // for kort kodeord
    [TestCase("Bilferie2027!", "ABC123")]    // ugyldigt kørekortnummer
    public async Task Register_WeakPasswordOrInvalidLicence_Returns400(string password, string licence)
    {
        var response = await _http.PostAsJsonAsync($"{UserUrl}/api/v1/auth/register", new
        {
            fullName = "Test Kunde",
            email = $"ny-{Guid.NewGuid():N}@test.dk",
            password,
            dateOfBirth = new DateTime(1995, 1, 1),
            driversLicenceNumber = licence,
            driversLicenceExpiry = DateTime.UtcNow.Date.AddYears(5)
        }, Json);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    // ---------- helpers ----------

    // Lukket om søndagen: flyt starten, så hverken afhentning eller aflevering er en søndag.
    private static DateTime OpenPeriodStart(DateTime start, int days)
    {
        while (start.DayOfWeek == DayOfWeek.Sunday || start.AddDays(days).DayOfWeek == DayOfWeek.Sunday)
            start = start.AddDays(1);
        return start;
    }

    // POST /api/v1/auth/login hos User Service -> JWT.
    private async Task<string> LoginAsync(string email, string password)
    {
        var response = await _http.PostAsJsonAsync($"{UserUrl}/api/v1/auth/login", new { email, password }, Json);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var login = await response.Content.ReadFromJsonAsync<LoginDto>(Json);
        return login!.Token;
    }

    // Sender et kald med JWT som Bearer-token (og evt. JSON-body).
    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string token, object? body = null)
    {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
            request.Content = JsonContent.Create(body, options: Json);
        return await _http.SendAsync(request);
    }

    private async Task<bool> IsUpAsync(string url)
    {
        try
        {
            var response = await _http.GetAsync(url);
            return (int)response.StatusCode < 500;
        }
        catch (HttpRequestException) { return false; }
        catch (TaskCanceledException) { return false; }
    }

    // Læser køen via RabbitMQ's management-API (samme data som i RabbitMQ-UI'et).
    private async Task<QueueInfo?> GetNotificationQueueAsync()
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{RabbitApiUrl}/api/queues/%2F/{NotificationQueue}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes($"{RabbitUser}:{RabbitPassword}")));

            var response = await _http.SendAsync(request);
            if (!response.IsSuccessStatusCode)
                return null;

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = doc.RootElement;
            var consumers = root.TryGetProperty("consumers", out var c) ? c.GetInt32() : 0;
            var acked = root.TryGetProperty("message_stats", out var stats) && stats.TryGetProperty("ack", out var a)
                ? a.GetInt64()
                : 0;
            return new QueueInfo(consumers, acked);
        }
        catch (HttpRequestException) { return null; }
        catch (TaskCanceledException) { return null; }
    }

    private static async Task<bool> WaitUntilAsync(Func<Task<bool>> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            if (await condition())
                return true;
            if (DateTime.UtcNow >= deadline)
                return false;
            await Task.Delay(500);
        }
    }

    private static string Env(string name, string fallback) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : fallback;

    private sealed record CarDto(int Id);
    private sealed record BookingDto(int Id, BookingStatus Status, decimal TotalPrice);
    private sealed record AvailabilityDto(bool IsAvailable);
    private sealed record QueueInfo(int Consumers, long Acked);
    private sealed record LoginDto(string Token);
}