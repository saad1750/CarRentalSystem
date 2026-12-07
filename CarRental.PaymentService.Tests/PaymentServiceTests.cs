using CarRental.PaymentService.Data;
using CarRental.PaymentService.Services;
using CarRental.Shared.Enums;
using CarRental.Shared.Events;
using Microsoft.EntityFrameworkCore;
using PaymentSvc = CarRental.PaymentService.Services.PaymentService;

namespace CarRental.PaymentService.Tests;

// Unit tests af betalingslogikken. Databasen er InMemory og RabbitMQ er en fake,
// så testene er hurtige og kræver ingen Docker.
// NB: InMemory understøtter ikke ExecuteUpdateAsync, så RefundAsync testes
// mod en rigtig PostgreSQL (Testcontainers) i en separat integrationstest.
[TestFixture]
public class PaymentServiceTests
{
    private FakePaymentEventPublisher _events = null!;
    private PaymentSvc _sut = null!;

    // Tæller, så hver test får sin egen database i hukommelsen.
    private static int _dbCounter;

    [SetUp]
    public void SetUp()
    {
        var options = new DbContextOptionsBuilder<PaymentDbContext>()
            .UseInMemoryDatabase($"payment-test-{Interlocked.Increment(ref _dbCounter)}")
            .Options;

        _events = new FakePaymentEventPublisher();
        _sut = new PaymentSvc(new PaymentDbContext(options), _events);
    }

    // ---------- Betaling ----------

    [Test]
    public async Task GetLatestByBookingIds_ReturnsOnePaymentPerBooking()
    {
        await _sut.ProcessPaymentAsync(bookingId: 1, amount: 500m);
        await _sut.ProcessPaymentAsync(bookingId: 2, amount: 700m);
        await _sut.ProcessPaymentAsync(bookingId: 3, amount: 900m);

        var result = await _sut.GetLatestByBookingIdsAsync(new[] { 1, 2, 99 });

        Assert.That(result.Select(p => p.BookingId), Is.EqualTo(new[] { 1, 2 }));
        Assert.That(result.Select(p => p.Amount), Is.EqualTo(new[] { 500m, 700m }));
    }

    [Test]
    public async Task ProcessPayment_Succeeds_PublishesPaymentSucceededEvent()
    {
        var payment = await _sut.ProcessPaymentAsync(bookingId: 1, amount: 1197m);

        Assert.That(payment.Status, Is.EqualTo(PaymentStatus.Succeeded));
        Assert.That(payment.Id, Is.GreaterThan(0));
        Assert.That(_events.Succeeded, Has.Count.EqualTo(1));
        Assert.That(_events.Succeeded[0].BookingId, Is.EqualTo(1));
        Assert.That(_events.Succeeded[0].PaymentId, Is.EqualTo(payment.Id));
        Assert.That(_events.Succeeded[0].Amount, Is.EqualTo(1197m));
        Assert.That(_events.Failed, Is.Empty);
    }

    [Test]
    public async Task ProcessPayment_TwoDifferentBookings_GetTwoPayments()
    {
        var first = await _sut.ProcessPaymentAsync(bookingId: 1, amount: 500m);
        var second = await _sut.ProcessPaymentAsync(bookingId: 2, amount: 500m);

        Assert.That(second.Id, Is.Not.EqualTo(first.Id));
        Assert.That(_events.Succeeded, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task ProcessPayment_SetsProcessedAt()
    {
        var payment = await _sut.ProcessPaymentAsync(bookingId: 1, amount: 250m);

        Assert.That(payment.ProcessedAt, Is.Not.Null);
    }

    // ---------- Idempotens ----------

    [Test]
    public async Task ProcessPayment_SameBookingTwice_ChargesOnlyOnce()
    {
        // Krav: samme booking betales aldrig to gange.
        var first = await _sut.ProcessPaymentAsync(bookingId: 1, amount: 500m);
        var second = await _sut.ProcessPaymentAsync(bookingId: 1, amount: 500m);

        Assert.That(second.Id, Is.EqualTo(first.Id));
        Assert.That(_events.Succeeded, Has.Count.EqualTo(1));
    }

    // ---------- Opslag ----------

    [Test]
    public async Task GetByBookingId_ReturnsThePayment()
    {
        var payment = await _sut.ProcessPaymentAsync(bookingId: 3, amount: 250m);

        var found = await _sut.GetByBookingIdAsync(3);

        Assert.That(found!.Id, Is.EqualTo(payment.Id));
    }

    [Test]
    public async Task GetByBookingId_Unknown_ReturnsNull()
    {
        Assert.That(await _sut.GetByBookingIdAsync(999), Is.Null);
    }

    // ---------- Idempotency-Key ----------

    [Test]
    public async Task ProcessPayment_SameIdempotencyKeyTwice_ReturnsSamePaymentAndOneEvent()
    {
        // Krav: gentagne requests (dobbeltklik, retry) må ikke give dobbelt effekt.
        var first = await _sut.ProcessPaymentAsync(bookingId: 1, amount: 500m, idempotencyKey: "key-1");
        var second = await _sut.ProcessPaymentAsync(bookingId: 1, amount: 500m, idempotencyKey: "key-1");

        Assert.That(second.Id, Is.EqualTo(first.Id));
        Assert.That(_events.Succeeded, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task ProcessPayment_SameKeyDifferentAmount_IsRejected()
    {
        await _sut.ProcessPaymentAsync(bookingId: 1, amount: 500m, idempotencyKey: "key-1");

        Assert.ThrowsAsync<IdempotencyKeyConflictException>(() =>
            _sut.ProcessPaymentAsync(bookingId: 1, amount: 999m, idempotencyKey: "key-1"));
        Assert.That(_events.Succeeded, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task ProcessPayment_SameKeyDifferentBooking_IsRejected()
    {
        await _sut.ProcessPaymentAsync(bookingId: 1, amount: 500m, idempotencyKey: "key-1");

        Assert.ThrowsAsync<IdempotencyKeyConflictException>(() =>
            _sut.ProcessPaymentAsync(bookingId: 2, amount: 500m, idempotencyKey: "key-1"));
        Assert.That(await _sut.GetByBookingIdAsync(2), Is.Null);
    }

    [Test]
    public async Task ProcessPayment_NewKeyForPaidBooking_ChargesOnlyOnce()
    {
        // Ny nøgle betyder ikke ny betaling: bookingen er allerede betalt.
        var first = await _sut.ProcessPaymentAsync(bookingId: 1, amount: 500m, idempotencyKey: "key-1");
        var second = await _sut.ProcessPaymentAsync(bookingId: 1, amount: 500m, idempotencyKey: "key-2");

        Assert.That(second.Id, Is.EqualTo(first.Id));
        Assert.That(_events.Succeeded, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task ProcessPayment_StoresTheIdempotencyKey()
    {
        var payment = await _sut.ProcessPaymentAsync(bookingId: 1, amount: 500m, idempotencyKey: "  key-1  ");

        Assert.That(payment.IdempotencyKey, Is.EqualTo("key-1"));
    }
}

// Falsk udgave af RabbitMQ-publisheren, så testen ikke kræver RabbitMQ.
public class FakePaymentEventPublisher : IPaymentEventPublisher
{
    public List<PaymentSucceededEvent> Succeeded { get; } = new();
    public List<PaymentFailedEvent> Failed { get; } = new();
    public List<PaymentRefundedEvent> Refunded { get; } = new();

    public Task PublishPaymentSucceededAsync(PaymentSucceededEvent paymentSucceeded)
    {
        Succeeded.Add(paymentSucceeded);
        return Task.CompletedTask;
    }

    public Task PublishPaymentFailedAsync(PaymentFailedEvent paymentFailed)
    {
        Failed.Add(paymentFailed);
        return Task.CompletedTask;
    }

    public Task PublishPaymentRefundedAsync(PaymentRefundedEvent paymentRefunded)
    {
        Refunded.Add(paymentRefunded);
        return Task.CompletedTask;
    }
}