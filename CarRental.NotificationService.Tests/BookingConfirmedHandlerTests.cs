using System.Text;
using System.Text.Json;
using CarRental.NotificationService.Consumers;
using CarRental.NotificationService.Tests.Fakes;
using CarRental.Shared.Events;
using Microsoft.Extensions.Logging.Abstractions;
using NotificationSvc = CarRental.NotificationService.Services.NotificationService;

namespace CarRental.NotificationService.Tests;

// Enhedstest af beskedhåndteringen (uden RabbitMQ).
[TestFixture]
public class BookingConfirmedHandlerTests
{
    private RecordingSender _sender = null!;
    private BookingConfirmedHandler _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _sender = new RecordingSender();
        var notificationService = new NotificationSvc([_sender], NullLogger<NotificationSvc>.Instance, TimeSpan.Zero);
        _sut = new BookingConfirmedHandler(notificationService, NullLogger<BookingConfirmedHandler>.Instance);
    }

    [Test]
    public async Task ValidMessage_SendsNotificationToCustomer()
    {
        var evt = new BookingConfirmedEvent { BookingId = 42, CustomerEmail = "lars@test.dk", TotalPrice = 837m };
        var body = JsonSerializer.SerializeToUtf8Bytes(evt, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        await _sut.HandleAsync(body);

        Assert.That(_sender.Sent, Has.Count.EqualTo(1));
        var sent = _sender.Sent.Single();
        Assert.That(sent.Recipient, Is.EqualTo("lars@test.dk"));
        Assert.That(sent.Body, Does.Contain("42"));
    }

    [Test]
    public void InvalidJson_Throws_SoMessageGoesToDeadLetter()
    {
        var body = Encoding.UTF8.GetBytes("not json");

        Assert.CatchAsync<JsonException>(() => _sut.HandleAsync(body));
        Assert.That(_sender.Sent, Is.Empty);
    }

    [Test]
    public void NullMessage_Throws()
    {
        var body = Encoding.UTF8.GetBytes("null");

        Assert.ThrowsAsync<InvalidOperationException>(() => _sut.HandleAsync(body));
    }
}