using CarRental.PaymentService.Data;
using CarRental.Shared.Enums;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;
using PaymentSvc = CarRental.PaymentService.Services.PaymentService;

namespace CarRental.PaymentService.Tests;

// Integrationstest: refund og saga-kompensation mod en RIGTIG PostgreSQL (Testcontainers).
// Nødvendigt fordi refund er én atomisk UPDATE og idempotens bygger på unikke indexes,
// som InMemory-databasen ikke understøtter. Kræver at Docker Desktop kører.
[TestFixture]
public class PaymentRefundIntegrationTests
{
    private PostgreSqlContainer _postgres = null!;
    private string _connectionString = null!;
    private FakePaymentEventPublisher _events = null!;
    private static int _dbCounter;

    [OneTimeSetUp]
    public async Task StartPostgres()
    {
        _postgres = new PostgreSqlBuilder().WithImage("postgres:16-alpine").Build();
        await _postgres.StartAsync();
    }

    [OneTimeTearDown]
    public async Task StopPostgres() => await _postgres.DisposeAsync();

    [SetUp]
    public async Task SetUp()
    {
        // Hver test får sin egen tomme database.
        _connectionString = new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString())
        {
            Database = $"payment_test_{Interlocked.Increment(ref _dbCounter)}"
        }.ConnectionString;

        // Kører de rigtige migrations -> tester også at migrationerne virker.
        await using var db = NewContext();
        await db.Database.MigrateAsync();

        _events = new FakePaymentEventPublisher();
    }

    private PaymentDbContext NewContext() =>
        new(new DbContextOptionsBuilder<PaymentDbContext>().UseNpgsql(_connectionString).Options);

    private PaymentSvc NewService() => new(NewContext(), _events);

    // ---------- Refund (saga-kompensation) ----------

    [Test]
    public async Task Refund_PaidBooking_SetsRefundedAndPublishesEvent()
    {
        await NewService().ProcessPaymentAsync(bookingId: 1, amount: 1000m);

        var refunded = await NewService().RefundAsync(bookingId: 1, refundAmount: 750m);

        Assert.That(refunded!.Status, Is.EqualTo(PaymentStatus.Refunded));
        Assert.That(refunded.RefundedAmount, Is.EqualTo(750m));
        Assert.That(_events.Refunded, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Refund_Twice_RefundsOnlyOnce()
    {
        // Idempotent: RabbitMQ kan levere samme besked to gange.
        await NewService().ProcessPaymentAsync(bookingId: 1, amount: 1000m);

        await NewService().RefundAsync(1, 1000m);
        await NewService().RefundAsync(1, 1000m);

        Assert.That(_events.Refunded, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Refund_NeverMoreThanPaid()
    {
        await NewService().ProcessPaymentAsync(bookingId: 1, amount: 500m);

        var refunded = await NewService().RefundAsync(1, 9999m);

        Assert.That(refunded!.RefundedAmount, Is.EqualTo(500m));
    }

    [Test]
    public async Task Refund_TenAtTheSameTime_OnlyOneWins()
    {
        await NewService().ProcessPaymentAsync(bookingId: 1, amount: 1000m);

        // 10 samtidige refunds, hver med sin egen forbindelse.
        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => NewService().RefundAsync(1, 1000m)));

        Assert.That(_events.Refunded, Has.Count.EqualTo(1));
    }

    // ---------- Commutative: rækkefølgen er ligegyldig ----------

    [Test]
    public async Task PaymentThenCancel_EndsRefunded()
    {
        await NewService().ProcessPaymentAsync(bookingId: 1, amount: 1000m);
        await NewService().HandleBookingCancelledAsync(bookingId: 1, refundAmount: 1000m);

        var payment = await NewService().GetByBookingIdAsync(1);
        Assert.That(payment!.Status, Is.EqualTo(PaymentStatus.Refunded));
    }

    [Test]
    public async Task CancelThenPayment_PaymentIsRejected()
    {
        await NewService().HandleBookingCancelledAsync(bookingId: 1, refundAmount: 1000m);
        var payment = await NewService().ProcessPaymentAsync(bookingId: 1, amount: 1000m);

        Assert.That(payment.Status, Is.EqualTo(PaymentStatus.Failed));
        Assert.That(payment.FailureReason, Is.EqualTo("Booking is cancelled."));
        Assert.That(_events.Succeeded, Is.Empty, "der må ikke trækkes penge");
    }

    [Test]
    public async Task CancelTwice_IsIdempotent()
    {
        await NewService().ProcessPaymentAsync(bookingId: 1, amount: 1000m);

        await NewService().HandleBookingCancelledAsync(1, 1000m);
        await NewService().HandleBookingCancelledAsync(1, 1000m);

        Assert.That(_events.Refunded, Has.Count.EqualTo(1));
    }

    // ---------- Idempotens mod rigtig database ----------

    [Test]
    public async Task SameIdempotencyKey_TenAtTheSameTime_OnlyOnePayment()
    {
        var results = await Task.WhenAll(Enumerable.Range(0, 10)
            .Select(_ => NewService().ProcessPaymentAsync(1, 500m, idempotencyKey: "same-key")));

        Assert.That(results.Select(p => p.Id).Distinct().Count(), Is.EqualTo(1));
        await using var db = NewContext();
        Assert.That(await db.Payments.CountAsync(), Is.EqualTo(1));
    }
}