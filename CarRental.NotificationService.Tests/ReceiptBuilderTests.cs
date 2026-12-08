using CarRental.NotificationService.Services;
using CarRental.Shared.Events;

namespace CarRental.NotificationService.Tests;

// Unit-test af selve kvitteringsteksten.
[TestFixture]
public class ReceiptBuilderTests
{
    private static readonly BookingConfirmedEvent Booking = new()
    {
        BookingId = 42,
        CustomerId = 2,
        CarId = 7,
        StartDate = new DateTime(2026, 12, 1),
        EndDate = new DateTime(2026, 12, 4),
        TotalPrice = 3297m
    };

    [Test]
    public void Subject_ContainsBookingNumber()
    {
        Assert.That(ReceiptBuilder.Subject(Booking), Is.EqualTo("Kvittering for din booking #42"));
    }

    [Test]
    public void Body_ContainsCustomerCarPeriodAndPriceInDanishFormat()
    {
        var body = ReceiptBuilder.Body(Booking, "Mette Hansen", "BMW 5 Series");

        Assert.That(body, Does.Contain("Hej Mette Hansen"));
        Assert.That(body, Does.Contain("#42"));
        Assert.That(body, Does.Contain("BMW 5 Series"));
        Assert.That(body, Does.Contain("01-12-2026"));
        Assert.That(body, Does.Contain("04-12-2026"));
        Assert.That(body, Does.Contain("3.297,00 kr."));
    }

    [Test]
    public void Body_WithoutNameAndCar_FallsBackToCarNumber()
    {
        var body = ReceiptBuilder.Body(Booking, customerName: null, carName: null);

        Assert.That(body, Does.StartWith("Hej,"));
        Assert.That(body, Does.Contain("Bil nr. 7"));
    }
}
