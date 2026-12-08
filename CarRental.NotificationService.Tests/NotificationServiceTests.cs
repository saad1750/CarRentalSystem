using CarRental.NotificationService.Services;
using CarRental.Shared.Events;
using Microsoft.Extensions.Logging.Abstractions;
using NotificationSvc = CarRental.NotificationService.Services.NotificationService;

namespace CarRental.NotificationService.Tests;

// Retry-ventetiden sættes til 0, så testene ikke venter 2 sek. pr. forsøg.
[TestFixture]
public class NotificationServiceTests
{
    private static readonly BookingConfirmedEvent Event = new()
    {
        BookingId = 1,
        CustomerId = 1,
        CustomerEmail = "lars@test.dk",
        CarId = 1,
        StartDate = new DateTime(2026, 12, 1),
        EndDate = new DateTime(2026, 12, 4),
        TotalPrice = 837m
    };

    private static NotificationSvc CreateSut(params INotificationSender[] senders) =>
        new(senders, NullLogger<NotificationSvc>.Instance, TimeSpan.Zero);

    [Test]
    public async Task SendsOnEveryChannel()
    {
        var email = new ScriptedSender("Email", true);
        var sms = new ScriptedSender("SMS", true);

        await CreateSut(email, sms).NotifyBookingConfirmedAsync(Event);

        Assert.That(email.Calls, Is.EqualTo(1));
        Assert.That(sms.Calls, Is.EqualTo(1));
        Assert.That(email.LastRecipient, Is.EqualTo("lars@test.dk"));
    }

    [Test]
    public async Task FailsTwiceThenSucceeds_RetriesUntilSuccess()
    {
        // Krav: fejlet afsendelse prøves igen.
        var email = new ScriptedSender("Email", false, false, true);

        await CreateSut(email).NotifyBookingConfirmedAsync(Event);

        Assert.That(email.Calls, Is.EqualTo(3));
    }

    [Test]
    public void AlwaysFails_StopsAfter3AttemptsAndDoesNotThrow()
    {
        // Krav: en fejlende notifikation må aldrig ramme bookingen.
        var email = new ScriptedSender("Email", false);

        Assert.DoesNotThrowAsync(() => CreateSut(email).NotifyBookingConfirmedAsync(Event));
        Assert.That(email.Calls, Is.EqualTo(3));
    }

    [Test]
    public async Task OneChannelFails_OtherChannelStillSends()
    {
        var sms = new ScriptedSender("SMS", false);
        var email = new ScriptedSender("Email", true);

        await CreateSut(sms, email).NotifyBookingConfirmedAsync(Event);

        Assert.That(email.Calls, Is.EqualTo(1));
    }

    // ---------- Indholdet af bekræftelsen ----------

    private static readonly BookingConfirmedEvent FullEvent = new()
    {
        BookingId = 12,
        CustomerId = 1,
        CustomerEmail = "lars@test.dk",
        CustomerName = "Lars Pedersen",
        CarId = 3,
        CarMake = "Toyota",
        CarModel = "Corolla",
        PickupLocation = "København",
        StartDate = new DateTime(2027, 1, 11, 9, 0, 0, DateTimeKind.Utc), // kl. 10 dansk tid
        EndDate = new DateTime(2027, 1, 13, 9, 0, 0, DateTimeKind.Utc),
        TotalPrice = 2274m
    };

    [Test]
    public void Receipt_FromEventFields_IsInDanish_WithCarTimesPlaceAndPrice()
    {
        // Siden Shared 2.1.0 står navn, mail og bil i eventet, så der skal ikke slås noget op.
        var subject = ReceiptBuilder.Subject(FullEvent);
        var body = ReceiptBuilder.Body(FullEvent, FullEvent.CustomerName, $"{FullEvent.CarMake} {FullEvent.CarModel}");

        Assert.That(subject, Is.EqualTo("Kvittering for din booking #12"));
        Assert.That(body, Does.Contain("Hej Lars Pedersen"));
        Assert.That(body, Does.Contain("Toyota Corolla"));
        Assert.That(body, Does.Contain("11-01-2027 kl. 10:00, København"));
        Assert.That(body, Does.Contain("13-01-2027 kl. 10:00"));
        Assert.That(body, Does.Contain("2.274,00 kr."));
    }

    [Test]
    public async Task EventWithEmail_IsSentToThatAddress()
    {
        var email = new ScriptedSender("Email", true);

        await CreateSut(email).NotifyBookingConfirmedAsync(FullEvent);

        Assert.That(email.LastRecipient, Is.EqualTo("lars@test.dk"));
    }

    [Test]
    public async Task NoEmail_NothingIsSent_AndNoException()
    {
        var email = new ScriptedSender("Email", true);
        var evt = new BookingConfirmedEvent { BookingId = 5, CustomerEmail = "" };

        await CreateSut(email).NotifyBookingConfirmedAsync(evt);

        Assert.That(email.Calls, Is.EqualTo(0));
    }

    // Falsk afsender: returnerer resultaterne i rækkefølge (den sidste gentages).
    private sealed class ScriptedSender : INotificationSender
    {
        private readonly bool[] _results;

        public ScriptedSender(string channel, params bool[] results)
        {
            Channel = channel;
            _results = results;
        }

        public string Channel { get; }
        public int Calls { get; private set; }
        public string? LastRecipient { get; private set; }

        public Task<bool> SendAsync(string recipient, string subject, string body)
        {
            LastRecipient = recipient;
            var result = _results[Math.Min(Calls, _results.Length - 1)];
            Calls++;
            return Task.FromResult(result);
        }
    }
}
