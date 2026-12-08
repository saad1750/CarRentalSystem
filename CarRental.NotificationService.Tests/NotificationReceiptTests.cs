using CarRental.NotificationService.Services;
using CarRental.NotificationService.Tests.Fakes;
using CarRental.Shared.Events;
using Microsoft.Extensions.Logging.Abstractions;
using NotificationSvc = CarRental.NotificationService.Services.NotificationService;

namespace CarRental.NotificationService.Tests;

// Mangler kundens mailadresse i eventet (fx et ældre event, eller User Service var nede, da
// bookingen blev bekræftet), slår NotificationService den op og sender til den rigtige adresse.
[TestFixture]
public class NotificationReceiptTests
{
    private static readonly BookingConfirmedEvent EventWithoutEmail = new()
    {
        BookingId = 5,
        CustomerId = 2,
        CustomerEmail = "",
        CarId = 7,
        StartDate = new DateTime(2026, 12, 1),
        EndDate = new DateTime(2026, 12, 4),
        TotalPrice = 3297m
    };

    private static NotificationSvc CreateSut(IBookingInfoClient bookingInfo, params INotificationSender[] senders) =>
        new(senders, NullLogger<NotificationSvc>.Instance, TimeSpan.Zero, bookingInfo);

    [Test]
    public async Task MissingEmail_IsLookedUpInUserService_AndReceiptIsSentThere()
    {
        var email = new RecordingSender("Email");
        var lookup = new FakeBookingInfo(new CustomerContact("Mette Hansen", "mette@test.dk"), "BMW 5 Series");

        await CreateSut(lookup, email).NotifyBookingConfirmedAsync(EventWithoutEmail);

        var sent = email.Sent.Single();
        Assert.That(lookup.LookedUpCustomerId, Is.EqualTo(2));
        Assert.That(sent.Recipient, Is.EqualTo("mette@test.dk"));
        Assert.That(sent.Subject, Is.EqualTo("Kvittering for din booking #5"));
        Assert.That(sent.Body, Does.Contain("Hej Mette Hansen"));
        Assert.That(sent.Body, Does.Contain("BMW 5 Series"));
        Assert.That(sent.Body, Does.Contain("3.297,00 kr."));
    }

    [Test]
    public void CustomerNotFound_NothingIsSent_AndNoException()
    {
        var email = new RecordingSender("Email");
        var lookup = new FakeBookingInfo(customer: null, carName: null);

        Assert.DoesNotThrowAsync(() => CreateSut(lookup, email).NotifyBookingConfirmedAsync(EventWithoutEmail));
        Assert.That(email.Sent, Is.Empty);
    }

    [Test]
    public async Task CarLookupFails_ReceiptIsStillSent_WithCarNumber()
    {
        var email = new RecordingSender("Email");
        var lookup = new FakeBookingInfo(new CustomerContact("Mette Hansen", "mette@test.dk"), carName: null);

        await CreateSut(lookup, email).NotifyBookingConfirmedAsync(EventWithoutEmail);

        Assert.That(email.Sent.Single().Body, Does.Contain("Bil nr. 7"));
    }

    [Test]
    public async Task EventAlreadyHasEmailNameAndCar_NothingIsLookedUp()
    {
        // Booking Service sender (siden Shared 2.1.0) det hele med, så opslagene springes over.
        var email = new RecordingSender("Email");
        var lookup = new FakeBookingInfo(new CustomerContact("Forkert Navn", "forkert@test.dk"), "Forkert bil");
        var full = new BookingConfirmedEvent
        {
            BookingId = 6, CustomerId = 2, CustomerEmail = "mette@test.dk", CustomerName = "Mette Hansen",
            CarId = 7, CarMake = "BMW", CarModel = "5 Series", StartDate = new DateTime(2026, 12, 1),
            EndDate = new DateTime(2026, 12, 4), TotalPrice = 3297m
        };

        await CreateSut(lookup, email).NotifyBookingConfirmedAsync(full);

        var sent = email.Sent.Single();
        Assert.That(lookup.LookedUpCustomerId, Is.Null);
        Assert.That(sent.Recipient, Is.EqualTo("mette@test.dk"));
        Assert.That(sent.Body, Does.Contain("BMW 5 Series"));
    }

    private sealed class FakeBookingInfo(CustomerContact? customer, string? carName) : IBookingInfoClient
    {
        public int? LookedUpCustomerId { get; private set; }

        public Task<CustomerContact?> GetCustomerAsync(int customerId, CancellationToken ct = default)
        {
            LookedUpCustomerId = customerId;
            return Task.FromResult(customer);
        }

        public Task<string?> GetCarNameAsync(int carId, CancellationToken ct = default) => Task.FromResult(carName);
    }
}
