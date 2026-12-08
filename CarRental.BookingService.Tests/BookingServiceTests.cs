using CarRental.BookingService.Data;
using CarRental.BookingService.Models;
using CarRental.BookingService.Queries;
using CarRental.BookingService.Services;
using CarRental.Shared.DTOs;
using CarRental.Shared.Enums;
using CarRental.Shared.Events;
using Microsoft.EntityFrameworkCore;
using BookingSvc = CarRental.BookingService.Services.BookingService;

namespace CarRental.BookingService.Tests;

[TestFixture]
public class BookingServiceTests
{
    private FakeCarServiceClient _cars = null!;
    private FakeUserServiceClient _users = null!;
    private FakeEventPublisher _events = null!;
    private BookingSvc _sut = null!;
    private BookingQueries _queries = null!;

    private const int CustomerId = 1;
    private const int CarId = 1;

    // Tæller, så hver test får sin egen database i hukommelsen.
    private static int _dbCounter;

    [SetUp]
    public void SetUp()
    {
        var options = new DbContextOptionsBuilder<BookingDbContext>()
            .UseInMemoryDatabase($"booking-test-{Interlocked.Increment(ref _dbCounter)}")
            .Options;

        _cars = new FakeCarServiceClient();
        _users = new FakeUserServiceClient();
        _events = new FakeEventPublisher();
        _options = options;
        _sut = new BookingSvc(new BookingDbContext(options), _cars, _users, _events);

        // CQRS: læsesiden får sin egen DbContext over samme database, ligesom i API'et,
        // hvor hver side får sin egen instans pr. request.
        _queries = new BookingQueries(new BookingDbContext(options));
    }

    private DbContextOptions<BookingDbContext> _options = null!;

    // ---------- Oprettelse ----------

    [Test]
    public async Task CreateBooking_ValidRequest_IsPendingAndReservesCar()
    {
        var result = await _sut.CreateBookingAsync(CustomerId, CarId, DateTime.UtcNow.AddDays(10), DateTime.UtcNow.AddDays(13));

        Assert.That(result.Success, Is.True);
        Assert.That(result.Booking!.Id, Is.GreaterThan(0));
        Assert.That(result.Booking.Status, Is.EqualTo(BookingStatus.Pending));
        Assert.That(result.Booking.TotalPrice, Is.EqualTo(1200m)); // 3 dage x 400
        Assert.That(_cars.Reserved, Does.Contain(CarId));
    }

    // ---------- Snapshot ----------

    [Test]
    public async Task CreateBooking_StoresSnapshotOfPriceAndCar()
    {
        var result = await _sut.CreateBookingAsync(CustomerId, CarId, DateTime.UtcNow.AddDays(10), DateTime.UtcNow.AddDays(13));

        var booking = result.Booking!;
        Assert.That(booking.PricePerDay, Is.EqualTo(400m));
        Assert.That(booking.TotalPrice, Is.EqualTo(1200m));
        Assert.That(booking.CarMake, Is.EqualTo("Toyota"));
        Assert.That(booking.CarModel, Is.EqualTo("Corolla"));
        Assert.That(booking.CarType, Is.EqualTo(CarType.Compact));
        Assert.That(booking.PickupLocation, Is.EqualTo("København"));
    }

    [Test]
    public async Task Snapshot_IsNotChangedWhenCarChangesLater()
    {
        var created = await _sut.CreateBookingAsync(CustomerId, CarId, DateTime.UtcNow.AddDays(10), DateTime.UtcNow.AddDays(13));

        // Bilen får ny pris og nyt navn i Car Service efter bookingen er lavet.
        _cars.PricePerDay = 999m;
        _cars.Model = "Corolla Touring";

        var stored = (await _queries.GetCustomerHistoryAsync(CustomerId)).Items.Single(b => b.Id == created.Booking!.Id);
        Assert.That(stored.PricePerDay, Is.EqualTo(400m));
        Assert.That(stored.TotalPrice, Is.EqualTo(1200m));
        Assert.That(stored.CarModel, Is.EqualTo("Corolla"));
    }

    [Test]
    public async Task Cancel_FeeIsBasedOnSnapshotPrice()
    {
        var booking = (await _sut.CreateBookingAsync(CustomerId, CarId, DateTime.UtcNow.AddHours(24), DateTime.UtcNow.AddHours(24 + 96))).Booking!;
        _cars.PricePerDay = 999m;

        var result = await _sut.CancelBookingAsync(booking.Id);

        Assert.That(result.Booking!.CancellationFee, Is.EqualTo(400m)); // 25% af 4 x 400, ikke den nye pris
    }

    // ---------- Idempotency-Key ----------

    [Test]
    public async Task CreateBooking_SameKeyTwice_ReturnsSameBookingAndReservesOnce()
    {
        var start = DateTime.UtcNow.AddDays(10);
        var end = start.AddDays(3);

        var first = await _sut.CreateBookingAsync(CustomerId, CarId, start, end, idempotencyKey: "key-1");
        var second = await _sut.CreateBookingAsync(CustomerId, CarId, start, end, idempotencyKey: "key-1");

        Assert.That(first.Success, Is.True);
        Assert.That(second.Success, Is.True);
        Assert.That(second.IsReplay, Is.True);
        Assert.That(second.Booking!.Id, Is.EqualTo(first.Booking!.Id));
        Assert.That(_cars.Reserved, Has.Count.EqualTo(1));
        Assert.That((await _queries.GetCustomerHistoryAsync(CustomerId)).Items, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task CreateBooking_SameKeyDifferentRequest_IsConflict()
    {
        var start = DateTime.UtcNow.AddDays(10);

        await _sut.CreateBookingAsync(CustomerId, CarId, start, start.AddDays(3), idempotencyKey: "key-1");
        var other = await _sut.CreateBookingAsync(CustomerId, carId: 2, start, start.AddDays(3), idempotencyKey: "key-1");

        Assert.That(other.Success, Is.False);
        Assert.That(other.IsConflict, Is.True);
        Assert.That(_cars.Reserved, Does.Not.Contain(2));
    }

    // ---------- Lukket om søndagen ----------

    // Næste søndag kl. 09:00 UTC (= kl. 10 dansk vintertid), mindst en uge frem.
    private static DateTime NextSunday()
    {
        var day = DateTime.UtcNow.Date.AddDays(7);
        while (day.DayOfWeek != DayOfWeek.Sunday) day = day.AddDays(1);
        return day.AddHours(9);
    }

    private BookingSvc WithOpeningHours() =>
        new(new BookingDbContext(_options), _cars, _users, _events, openingHours: new CarRental.BookingService.Services.OpeningHours());

    [Test]
    public async Task CreateBooking_PickupOnSunday_IsRejected()
    {
        var sunday = NextSunday();

        var result = await WithOpeningHours().CreateBookingAsync(CustomerId, CarId, sunday, sunday.AddDays(2));

        Assert.That(result.Success, Is.False);
        Assert.That(result.Error, Is.EqualTo(CarRental.BookingService.Services.OpeningHours.ClosedMessage));
        Assert.That(_cars.Reserved, Is.Empty, "bilen må ikke reserveres");
    }

    [Test]
    public async Task CreateBooking_ReturnOnSunday_IsRejected()
    {
        var sunday = NextSunday();

        var result = await WithOpeningHours().CreateBookingAsync(CustomerId, CarId, sunday.AddDays(-2), sunday);

        Assert.That(result.Success, Is.False);
        Assert.That(result.Error, Is.EqualTo(CarRental.BookingService.Services.OpeningHours.ClosedMessage));
    }

    [Test]
    public async Task CreateBooking_MondayToWednesday_IsAccepted()
    {
        var monday = NextSunday().AddDays(1);

        var result = await WithOpeningHours().CreateBookingAsync(CustomerId, CarId, monday, monday.AddDays(2));

        Assert.That(result.Success, Is.True);
    }

    [Test]
    public async Task CreateBooking_AsksUserServiceThatLicenceIsValidUntilReturn()
    {
        var start = DateTime.UtcNow.AddDays(10);
        var end = start.AddDays(3);

        await _sut.CreateBookingAsync(CustomerId, CarId, start, end);

        // Kørekortet skal gælde hele lejeperioden – ikke kun i dag.
        Assert.That(_users.LastValidUntil, Is.EqualTo(end));
    }

    [Test]
    public async Task CreateBooking_RejectedRequest_KeyCanBeRetried()
    {
        var start = DateTime.UtcNow.AddDays(10);
        _users.IsEligible = false;

        var rejected = await _sut.CreateBookingAsync(CustomerId, CarId, start, start.AddDays(3), idempotencyKey: "key-1");
        _users.IsEligible = true;
        var retried = await _sut.CreateBookingAsync(CustomerId, CarId, start, start.AddDays(3), idempotencyKey: "key-1");

        Assert.That(rejected.Success, Is.False);
        Assert.That(retried.Success, Is.True);
        Assert.That(retried.IsReplay, Is.False);
    }

    [Test]
    public async Task CreateBooking_DifferentKeys_CreateSeparateBookings()
    {
        var start = DateTime.UtcNow.AddDays(10);

        var first = await _sut.CreateBookingAsync(CustomerId, carId: 1, start, start.AddDays(3), idempotencyKey: "key-1");
        var second = await _sut.CreateBookingAsync(CustomerId, carId: 2, start, start.AddDays(3), idempotencyKey: "key-2");

        Assert.That(second.Booking!.Id, Is.Not.EqualTo(first.Booking!.Id));
        Assert.That(_cars.Reserved, Is.EqualTo(new[] { 1, 2 }));
    }

    [Test]
    public async Task CreateBooking_EndBeforeStart_IsRejected()
    {
        var result = await _sut.CreateBookingAsync(CustomerId, CarId, DateTime.UtcNow.AddDays(5), DateTime.UtcNow.AddDays(3));

        Assert.That(result.Success, Is.False);
        Assert.That(_cars.Reserved, Is.Empty);
    }

    [Test]
    public async Task CreateBooking_CustomerUnder21_IsRejected()
    {
        _users.IsEligible = false;
        _users.Reason = "Customer is under 21 years old";

        var result = await _sut.CreateBookingAsync(CustomerId, CarId, DateTime.UtcNow.AddDays(10), DateTime.UtcNow.AddDays(12));

        Assert.That(result.Success, Is.False);
        Assert.That(result.Error, Is.EqualTo("Customer is under 21 years old"));
        Assert.That(_cars.Reserved, Is.Empty);
    }

    [Test]
    public async Task CreateBooking_CarAlreadyReserved_IsRejected()
    {
        _cars.ReserveSucceeds = false; // en anden kunde nåede det først

        var result = await _sut.CreateBookingAsync(CustomerId, CarId, DateTime.UtcNow.AddDays(10), DateTime.UtcNow.AddDays(12));

        Assert.That(result.Success, Is.False);
    }

    [Test]
    public async Task CreateBooking_OverlapsExistingBooking_IsRejected()
    {
        await _sut.CreateBookingAsync(CustomerId, CarId, DateTime.UtcNow.AddDays(10), DateTime.UtcNow.AddDays(15));

        var result = await _sut.CreateBookingAsync(2, CarId, DateTime.UtcNow.AddDays(12), DateTime.UtcNow.AddDays(18));

        Assert.That(result.Success, Is.False);
    }

    // ---------- Annullering ----------

    [Test]
    public async Task Cancel_MoreThan48HoursBefore_IsFree()
    {
        var booking = (await _sut.CreateBookingAsync(CustomerId, CarId, DateTime.UtcNow.AddDays(5), DateTime.UtcNow.AddDays(7))).Booking!;

        var result = await _sut.CancelBookingAsync(booking.Id);

        Assert.That(result.Booking!.Status, Is.EqualTo(BookingStatus.CancelledFree));
        Assert.That(result.Booking.CancellationFee, Is.EqualTo(0m));
        Assert.That(_cars.Released, Does.Contain(CarId));
    }

    [Test]
    public async Task Cancel_LessThan48HoursBefore_Costs25Percent()
    {
        var start = DateTime.UtcNow.AddHours(24);
        var booking = (await _sut.CreateBookingAsync(CustomerId, CarId, start, start.AddDays(4))).Booking!;

        var result = await _sut.CancelBookingAsync(booking.Id);

        Assert.That(result.Booking!.Status, Is.EqualTo(BookingStatus.CancelledWithFee));
        Assert.That(result.Booking.CancellationFee, Is.EqualTo(400m)); // 25% af 4 x 400
    }

    // Security: en kunde må kun annullere sine egne bookinger.
    [Test]
    public async Task Cancel_AnotherCustomersBooking_IsForbidden_AndNothingChanges()
    {
        var booking = (await _sut.CreateBookingAsync(CustomerId, CarId, DateTime.UtcNow.AddDays(5), DateTime.UtcNow.AddDays(7))).Booking!;

        var result = await _sut.CancelBookingAsync(booking.Id, requestedByCustomerId: CustomerId + 1);

        Assert.That(result.Success, Is.False);
        Assert.That(result.IsForbidden, Is.True);
        await using var db = new BookingDbContext(_options);
        Assert.That((await db.Bookings.FindAsync(booking.Id))!.Status, Is.EqualTo(BookingStatus.Pending));
        Assert.That(_cars.Released, Does.Not.Contain(CarId));
    }

    [Test]
    public async Task Cancel_OwnBooking_AsCustomer_Succeeds()
    {
        var booking = (await _sut.CreateBookingAsync(CustomerId, CarId, DateTime.UtcNow.AddDays(5), DateTime.UtcNow.AddDays(7))).Booking!;

        var result = await _sut.CancelBookingAsync(booking.Id, requestedByCustomerId: CustomerId);

        Assert.That(result.Success, Is.True);
        Assert.That(result.Booking!.Status, Is.EqualTo(BookingStatus.CancelledFree));
    }

    // Saga-kompensation: annullering sender booking.cancelled, så Payment Service refunderer.
    [Test]
    public async Task Cancel_Free_PublishesBookingCancelledWithFullRefund()
    {
        var booking = (await _sut.CreateBookingAsync(CustomerId, CarId, DateTime.UtcNow.AddDays(5), DateTime.UtcNow.AddDays(7))).Booking!;

        await _sut.CancelBookingAsync(booking.Id);

        Assert.That(_events.Cancelled, Has.Count.EqualTo(1));
        Assert.That(_events.Cancelled[0].BookingId, Is.EqualTo(booking.Id));
        Assert.That(_events.Cancelled[0].RefundAmount, Is.EqualTo(booking.TotalPrice));
    }

    [Test]
    public async Task Cancel_WithFee_PublishesBookingCancelledWithRefundMinusFee()
    {
        var start = DateTime.UtcNow.AddHours(24);
        var booking = (await _sut.CreateBookingAsync(CustomerId, CarId, start, start.AddDays(4))).Booking!;

        await _sut.CancelBookingAsync(booking.Id);

        Assert.That(_events.Cancelled, Has.Count.EqualTo(1));
        Assert.That(_events.Cancelled[0].RefundAmount, Is.EqualTo(1200m)); // 1600 - 25% gebyr
    }

    [Test]
    public async Task Cancel_AfterPickup_PublishesNothing()
    {
        var booking = (await _sut.CreateBookingAsync(CustomerId, CarId, DateTime.UtcNow.AddDays(5), DateTime.UtcNow.AddDays(7))).Booking!;
        await _sut.ConfirmBookingAsync(booking.Id);
        await _sut.ConfirmPickupAsync(booking.Id);

        await _sut.CancelBookingAsync(booking.Id);

        Assert.That(_events.Cancelled, Is.Empty);
    }

    [Test]
    public async Task Cancel_AfterPickup_IsRejected()
    {
        var booking = (await _sut.CreateBookingAsync(CustomerId, CarId, DateTime.UtcNow.AddDays(5), DateTime.UtcNow.AddDays(7))).Booking!;
        await _sut.ConfirmBookingAsync(booking.Id);
        await _sut.ConfirmPickupAsync(booking.Id);

        var result = await _sut.CancelBookingAsync(booking.Id);

        Assert.That(result.Success, Is.False);
    }

    // ---------- Betaling (via RabbitMQ) ----------

    [Test]
    public async Task PaymentFailed_BookingFailsAndCarIsReleased()
    {
        var booking = (await _sut.CreateBookingAsync(CustomerId, CarId, DateTime.UtcNow.AddDays(10), DateTime.UtcNow.AddDays(12))).Booking!;

        await _sut.HandlePaymentFailedAsync(booking.Id);

        Assert.That(booking.Status, Is.EqualTo(BookingStatus.Failed));
        Assert.That(_cars.Released, Does.Contain(CarId));
    }

    [Test]
    public async Task ConfirmBooking_PublishesBookingConfirmedEvent()
    {
        var booking = (await _sut.CreateBookingAsync(CustomerId, CarId, DateTime.UtcNow.AddDays(10), DateTime.UtcNow.AddDays(12))).Booking!;

        await _sut.ConfirmBookingAsync(booking.Id);

        Assert.That(booking.Status, Is.EqualTo(BookingStatus.Confirmed));
        Assert.That(_events.Published, Has.Count.EqualTo(1));
        Assert.That(_events.Published[0].BookingId, Is.EqualTo(booking.Id));
    }

    [Test]
    public async Task ConfirmBooking_EventCarriesCustomerEmailAndCar()
    {
        // Notification Service skal kunne skrive "Din booking af Toyota Corolla ..." til den rigtige e-mail.
        var booking = (await _sut.CreateBookingAsync(CustomerId, CarId, DateTime.UtcNow.AddDays(10), DateTime.UtcNow.AddDays(12))).Booking!;

        await _sut.ConfirmBookingAsync(booking.Id);

        var evt = _events.Published.Single();
        Assert.That(evt.CustomerEmail, Is.EqualTo(_users.Email));
        Assert.That(evt.CustomerName, Is.EqualTo(_users.FullName));
        Assert.That(evt.CarMake, Is.EqualTo("Toyota"));
        Assert.That(evt.CarModel, Is.EqualTo("Corolla"));
        Assert.That(evt.PickupLocation, Is.EqualTo("København"));
    }

    [Test]
    public async Task ConfirmBooking_UserServiceDown_StillConfirmsAndPublishes()
    {
        var booking = (await _sut.CreateBookingAsync(CustomerId, CarId, DateTime.UtcNow.AddDays(10), DateTime.UtcNow.AddDays(12))).Booking!;
        _users.Available = false;

        await _sut.ConfirmBookingAsync(booking.Id);

        // Bookingen må aldrig afhænge af notifikationen.
        Assert.That(booking.Status, Is.EqualTo(BookingStatus.Confirmed));
        Assert.That(_events.Published.Single().CustomerEmail, Is.Empty);
    }

    [Test]
    public async Task ConfirmBooking_SameMessageTwice_PublishesOnlyOnce()
    {
        // RabbitMQ kan levere samme besked to gange.
        var booking = (await _sut.CreateBookingAsync(CustomerId, CarId, DateTime.UtcNow.AddDays(10), DateTime.UtcNow.AddDays(12))).Booking!;

        await _sut.ConfirmBookingAsync(booking.Id);
        await _sut.ConfirmBookingAsync(booking.Id);

        Assert.That(_events.Published, Has.Count.EqualTo(1));
    }

    // ---------- Saga: reservér bil -> betaling -> bekræft, med kompensation ----------

    [Test]
    public async Task Saga_NewBooking_WaitsForPaymentWithDeadline()
    {
        var booking = (await _sut.CreateBookingAsync(CustomerId, CarId, DateTime.UtcNow.AddDays(10), DateTime.UtcNow.AddDays(12))).Booking!;

        Assert.That(booking.Status, Is.EqualTo(BookingStatus.Pending));
        Assert.That(booking.PaymentDeadline, Is.EqualTo(booking.CreatedAt.AddMinutes(15)));
        Assert.That(_cars.Reserved, Does.Contain(CarId));
    }

    [Test]
    public async Task Saga_PaymentSucceeded_BookingIsConfirmedAndCarStaysReserved()
    {
        var booking = (await _sut.CreateBookingAsync(CustomerId, CarId, DateTime.UtcNow.AddDays(10), DateTime.UtcNow.AddDays(12))).Booking!;

        await _sut.ConfirmBookingAsync(booking.Id);
        var expired = await _sut.ExpireOverdueBookingsAsync(DateTime.UtcNow.AddHours(1));

        Assert.That(booking.Status, Is.EqualTo(BookingStatus.Confirmed));
        Assert.That(expired, Is.EqualTo(0));
        Assert.That(_cars.Released, Is.Empty);
    }

    [Test]
    public async Task Saga_PaymentFailed_StoresReasonAndReleasesCar()
    {
        var booking = (await _sut.CreateBookingAsync(CustomerId, CarId, DateTime.UtcNow.AddDays(10), DateTime.UtcNow.AddDays(12))).Booking!;

        await _sut.HandlePaymentFailedAsync(booking.Id, "Card declined");

        Assert.That(booking.Status, Is.EqualTo(BookingStatus.Failed));
        Assert.That(booking.FailureReason, Is.EqualTo("Payment failed: Card declined"));
        Assert.That(booking.CarReleasePending, Is.False);
        Assert.That(_cars.Released, Is.EqualTo(new[] { CarId }));
    }

    [Test]
    public async Task Saga_PaymentFailedTwice_ReleasesCarOnlyOnce()
    {
        var booking = (await _sut.CreateBookingAsync(CustomerId, CarId, DateTime.UtcNow.AddDays(10), DateTime.UtcNow.AddDays(12))).Booking!;

        await _sut.HandlePaymentFailedAsync(booking.Id);
        await _sut.HandlePaymentFailedAsync(booking.Id);

        Assert.That(_cars.Released, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Saga_NoPaymentBeforeDeadline_BookingExpiresAndCarIsReleased()
    {
        var booking = (await _sut.CreateBookingAsync(CustomerId, CarId, DateTime.UtcNow.AddDays(10), DateTime.UtcNow.AddDays(12))).Booking!;

        var expired = await _sut.ExpireOverdueBookingsAsync(booking.PaymentDeadline.AddSeconds(1));

        Assert.That(expired, Is.EqualTo(1));
        Assert.That(booking.Status, Is.EqualTo(BookingStatus.Failed));
        Assert.That(booking.FailureReason, Is.EqualTo("Payment was not received in time."));
        Assert.That(_cars.Released, Does.Contain(CarId));
    }

    [Test]
    public async Task Saga_BeforeDeadline_BookingKeepsWaiting()
    {
        var booking = (await _sut.CreateBookingAsync(CustomerId, CarId, DateTime.UtcNow.AddDays(10), DateTime.UtcNow.AddDays(12))).Booking!;

        var expired = await _sut.ExpireOverdueBookingsAsync(booking.PaymentDeadline.AddSeconds(-1));

        Assert.That(expired, Is.EqualTo(0));
        Assert.That(booking.Status, Is.EqualTo(BookingStatus.Pending));
        Assert.That(_cars.Released, Is.Empty);
    }

    [Test]
    public async Task Saga_CarServiceDownDuringCompensation_ReleaseIsRetriedLater()
    {
        var booking = (await _sut.CreateBookingAsync(CustomerId, CarId, DateTime.UtcNow.AddDays(10), DateTime.UtcNow.AddDays(12))).Booking!;
        _cars.ReleaseSucceeds = false;

        await _sut.HandlePaymentFailedAsync(booking.Id);

        Assert.That(booking.Status, Is.EqualTo(BookingStatus.Failed));
        Assert.That(booking.CarReleasePending, Is.True);

        // Car Service er oppe igen, og workeren prøver igen.
        _cars.ReleaseSucceeds = true;
        var released = await _sut.RetryCarReleasesAsync();

        Assert.That(released, Is.EqualTo(1));
        Assert.That(booking.CarReleasePending, Is.False);
        Assert.That(_cars.Released, Does.Contain(CarId));
    }

    [Test]
    public void Saga_BookingCannotBeSaved_ReservedCarIsReleased()
    {
        var sut = new BookingSvc(new FailingBookingDbContext(_options), _cars, _users, _events);

        Assert.ThrowsAsync<DbUpdateException>(() =>
            sut.CreateBookingAsync(CustomerId, CarId, DateTime.UtcNow.AddDays(10), DateTime.UtcNow.AddDays(12)));

        Assert.That(_cars.Reserved, Does.Contain(CarId));
        Assert.That(_cars.Released, Does.Contain(CarId));
    }

    // ---------- Commutative handlers: rækkefølgen af betalings-events er ligegyldig ----------

    private async Task<Booking> NewBookingAsync(int carId = CarId) =>
        (await _sut.CreateBookingAsync(CustomerId, carId, DateTime.UtcNow.AddDays(10), DateTime.UtcNow.AddDays(12))).Booking!;

    [Test]
    public async Task Payment_SucceededThenFailed_EndsConfirmed()
    {
        var booking = await NewBookingAsync();

        await _sut.ConfirmBookingAsync(booking.Id, paymentId: 2);
        await _sut.HandlePaymentFailedAsync(booking.Id, "Card declined", paymentId: 1);

        Assert.That(booking.Status, Is.EqualTo(BookingStatus.Confirmed));
        Assert.That(_cars.Released, Is.Empty);
    }

    [Test]
    public async Task Payment_FailedThenSucceeded_EndsConfirmed()
    {
        var booking = await NewBookingAsync();

        await _sut.HandlePaymentFailedAsync(booking.Id, "Card declined", paymentId: 1);
        await _sut.ConfirmBookingAsync(booking.Id, paymentId: 2);

        Assert.That(booking.Status, Is.EqualTo(BookingStatus.Confirmed));
        Assert.That(booking.FailureReason, Is.Null);
        Assert.That(booking.RefundRequired, Is.False);
        Assert.That(_events.Published, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Payment_BothOrders_GiveSameResult()
    {
        var first = await NewBookingAsync(carId: 1);
        await _sut.ConfirmBookingAsync(first.Id, paymentId: 11);
        await _sut.HandlePaymentFailedAsync(first.Id, "Card declined", paymentId: 10);

        var second = await NewBookingAsync(carId: 2);
        await _sut.HandlePaymentFailedAsync(second.Id, "Card declined", paymentId: 20);
        await _sut.ConfirmBookingAsync(second.Id, paymentId: 21);

        Assert.That(second.Status, Is.EqualTo(first.Status));
        Assert.That(second.PaidAt, Is.Not.Null);
        Assert.That(second.RefundRequired, Is.EqualTo(first.RefundRequired));
        Assert.That(_events.Published, Has.Count.EqualTo(2)); // én bekræftelse pr. booking
    }

    [Test]
    public async Task Payment_ArrivesWhileCarReleaseIsPending_KeepsCarWithoutNewReservation()
    {
        var booking = await NewBookingAsync();
        _cars.ReleaseSucceeds = false;

        await _sut.HandlePaymentFailedAsync(booking.Id, "Card declined", paymentId: 1);
        await _sut.ConfirmBookingAsync(booking.Id, paymentId: 2);

        Assert.That(booking.Status, Is.EqualTo(BookingStatus.Confirmed));
        Assert.That(booking.CarReleasePending, Is.False);
        Assert.That(_cars.Reserved, Has.Count.EqualTo(1));
        Assert.That(await _sut.RetryCarReleasesAsync(), Is.EqualTo(0));
    }

    [Test]
    public async Task Payment_AfterTimeout_CarStillFree_BookingIsConfirmed()
    {
        var booking = await NewBookingAsync();
        await _sut.ExpireOverdueBookingsAsync(booking.PaymentDeadline.AddSeconds(1));

        var result = await _sut.ConfirmBookingAsync(booking.Id, paymentId: 1);

        Assert.That(result.Success, Is.True);
        Assert.That(booking.Status, Is.EqualTo(BookingStatus.Confirmed));
        Assert.That(_cars.Reserved, Has.Count.EqualTo(2)); // reserveret, frigivet, reserveret igen
    }

    [Test]
    public async Task Payment_AfterTimeout_CarTakenByOthers_RefundRequired()
    {
        var booking = await NewBookingAsync();
        await _sut.ExpireOverdueBookingsAsync(booking.PaymentDeadline.AddSeconds(1));
        _cars.ReserveSucceeds = false; // en anden kunde har nået at booke bilen

        var result = await _sut.ConfirmBookingAsync(booking.Id, paymentId: 1);

        Assert.That(result.Success, Is.False);
        Assert.That(booking.Status, Is.EqualTo(BookingStatus.Failed));
        Assert.That(booking.RefundRequired, Is.True);
        Assert.That(booking.PaidAt, Is.Not.Null);

        // Payment Service får besked, så kunden får hele beløbet tilbage.
        Assert.That(_events.Cancelled.Single().RefundAmount, Is.EqualTo(booking.TotalPrice));
    }

    [Test]
    public async Task Payment_AfterCustomerCancelled_RefundRequired()
    {
        var booking = await NewBookingAsync();
        await _sut.CancelBookingAsync(booking.Id);

        await _sut.ConfirmBookingAsync(booking.Id, paymentId: 1);

        Assert.That(booking.Status, Is.EqualTo(BookingStatus.CancelledFree));
        Assert.That(booking.RefundRequired, Is.True);
        Assert.That(_events.Published, Is.Empty);

        // Én gang ved annulleringen og én gang til, da betalingen alligevel kom.
        Assert.That(_events.Cancelled, Has.Count.EqualTo(2));
    }

    // ---------- booking.cancelled må aldrig gå tabt ----------

    [Test]
    public async Task Cancel_RabbitMqDown_CancellationStillSucceedsAndEventIsRetried()
    {
        var booking = await NewBookingAsync();
        _events.CancelSucceeds = false;

        var result = await _sut.CancelBookingAsync(booking.Id);

        Assert.That(result.Success, Is.True);
        Assert.That(booking.Status, Is.EqualTo(BookingStatus.CancelledFree));
        Assert.That(booking.CancellationEventPending, Is.True);
        Assert.That(_events.Cancelled, Is.Empty);

        // RabbitMQ er oppe igen, og BookingSagaWorker prøver igen.
        _events.CancelSucceeds = true;
        var sent = await _sut.RetryCancellationEventsAsync();

        Assert.That(sent, Is.EqualTo(1));
        Assert.That(booking.CancellationEventPending, Is.False);
        Assert.That(_events.Cancelled.Single().RefundAmount, Is.EqualTo(booking.TotalPrice));
    }

    [Test]
    public async Task Cancel_EventSent_NothingLeftToRetry()
    {
        var booking = await NewBookingAsync();

        await _sut.CancelBookingAsync(booking.Id);

        Assert.That(booking.CancellationEventPending, Is.False);
        Assert.That(await _sut.RetryCancellationEventsAsync(), Is.EqualTo(0));
        Assert.That(_events.Cancelled, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Payment_SameEventTwice_IsProcessedOnce()
    {
        var booking = await NewBookingAsync();

        await _sut.HandlePaymentFailedAsync(booking.Id, "Card declined", paymentId: 1);
        await _sut.ConfirmBookingAsync(booking.Id, paymentId: 2);
        await _sut.HandlePaymentFailedAsync(booking.Id, "Card declined", paymentId: 1); // dublet
        await _sut.ConfirmBookingAsync(booking.Id, paymentId: 2);                        // dublet

        Assert.That(booking.Status, Is.EqualTo(BookingStatus.Confirmed));
        Assert.That(_cars.Released, Has.Count.EqualTo(1));
        Assert.That(_events.Published, Has.Count.EqualTo(1));
    }

    // ---------- CQRS: læsesiden (BookingQueries) ----------

    [Test]
    public async Task Queries_GetBooking_ReturnsReadModelWithCalculatedFields()
    {
        var booking = await NewBookingAsync();

        var view = await _queries.GetBookingAsync(booking.Id);

        Assert.That(view, Is.Not.Null);
        Assert.That(view!.CarModel, Is.EqualTo("Corolla"));
        Assert.That(view.DurationInDays, Is.EqualTo(2));
        Assert.That(view.TotalPrice, Is.EqualTo(800m));
        Assert.That(view.CanBeCancelled, Is.True);
        Assert.That(view.RefundAmount, Is.Null); // ikke annulleret
    }

    [Test]
    public async Task Queries_GetBooking_UnknownId_ReturnsNull()
    {
        Assert.That(await _queries.GetBookingAsync(999), Is.Null);
    }

    [Test]
    public async Task Queries_SeeCommandsWhenTheyAreSaved()
    {
        var booking = await NewBookingAsync();

        await _sut.CancelBookingAsync(booking.Id);
        var view = await _queries.GetBookingAsync(booking.Id);

        Assert.That(view!.Status, Is.EqualTo(BookingStatus.CancelledFree));
        Assert.That(view.RefundAmount, Is.EqualTo(800m));
        Assert.That(view.CanBeCancelled, Is.False);
    }

    [Test]
    public async Task Queries_CustomerHistory_OnlyThatCustomerNewestFirst()
    {
        var first = await NewBookingAsync(carId: 1);
        var second = await NewBookingAsync(carId: 2);
        await _sut.CreateBookingAsync(customerId: 2, carId: 3, DateTime.UtcNow.AddDays(10), DateTime.UtcNow.AddDays(12));

        var history = await _queries.GetCustomerHistoryAsync(CustomerId);

        Assert.That(history.Items.Select(b => b.Id), Is.EqualTo(new[] { second.Id, first.Id }));
    }

    [Test]
    public async Task Queries_Search_FiltersByStatusAndCar()
    {
        var pending = await NewBookingAsync(carId: 1);
        var confirmed = await NewBookingAsync(carId: 2);
        await _sut.ConfirmBookingAsync(confirmed.Id, paymentId: 1);

        var pendingOnly = await _queries.SearchAsync(new BookingFilter(Status: BookingStatus.Pending));
        var carTwo = await _queries.SearchAsync(new BookingFilter(CarId: 2));

        Assert.That(pendingOnly.Items.Select(b => b.Id), Is.EqualTo(new[] { pending.Id }));
        Assert.That(carTwo.Items.Select(b => b.Id), Is.EqualTo(new[] { confirmed.Id }));
    }

    [Test]
    public async Task Queries_Search_FiltersByPeriodAndPages()
    {
        var early = (await _sut.CreateBookingAsync(CustomerId, 1, DateTime.UtcNow.AddDays(5), DateTime.UtcNow.AddDays(7))).Booking!;
        var late = (await _sut.CreateBookingAsync(CustomerId, 2, DateTime.UtcNow.AddDays(30), DateTime.UtcNow.AddDays(32))).Booking!;

        var inPeriod = await _queries.SearchAsync(new BookingFilter(From: DateTime.UtcNow.AddDays(25), To: DateTime.UtcNow.AddDays(40)));
        var pageOne = await _queries.SearchAsync(new BookingFilter(PageSize: 1));
        var pageTwo = await _queries.SearchAsync(new BookingFilter(Page: 2, PageSize: 1));

        Assert.That(inPeriod.Items.Select(b => b.Id), Is.EqualTo(new[] { late.Id }));
        Assert.That(pageOne.Items.Single().Id, Is.EqualTo(late.Id));   // nyeste start først
        Assert.That(pageTwo.Items.Single().Id, Is.EqualTo(early.Id));
    }

    [Test]
    public async Task Queries_History_IsPaged()
    {
        var first = await NewBookingAsync(carId: 1);
        var second = await NewBookingAsync(carId: 2);
        var third = await NewBookingAsync(carId: 3);

        var pageOne = await _queries.GetCustomerHistoryAsync(CustomerId, page: 1, pageSize: 2);
        var pageTwo = await _queries.GetCustomerHistoryAsync(CustomerId, page: 2, pageSize: 2);

        Assert.That(pageOne.Items.Select(b => b.Id), Is.EqualTo(new[] { third.Id, second.Id })); // nyeste først
        Assert.That(pageTwo.Items.Select(b => b.Id), Is.EqualTo(new[] { first.Id }));
        Assert.That(pageOne.TotalCount, Is.EqualTo(3));
        Assert.That(pageOne.TotalPages, Is.EqualTo(2));
        Assert.That(pageOne.HasNextPage, Is.True);
        Assert.That(pageTwo.HasNextPage, Is.False);
    }

    [Test]
    public async Task Queries_History_InvalidPageValuesAreCorrected()
    {
        await NewBookingAsync();

        var result = await _queries.GetCustomerHistoryAsync(CustomerId, page: -3, pageSize: 5000);

        Assert.That(result.Page, Is.EqualTo(1));
        Assert.That(result.PageSize, Is.EqualTo(100));
        Assert.That(result.Items, Has.Count.EqualTo(1));
    }
}

// Database, der fejler ved gem. Bruges til at teste sagaens kompensation.
public class FailingBookingDbContext : BookingDbContext
{
    public FailingBookingDbContext(DbContextOptions<BookingDbContext> options) : base(options) { }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
        throw new DbUpdateException("Simulated database failure");
}

// ---------- Fakes: falske udgaver af Car Service, User Service og RabbitMQ ----------
// Så testes Booking Service alene, uden at de andre services skal køre.

public class FakeCarServiceClient : ICarServiceClient
{
    public bool ReserveSucceeds { get; set; } = true;
    public decimal PricePerDay { get; set; } = 400m;
    public string Model { get; set; } = "Corolla";
    public List<int> Reserved { get; } = new();
    public List<int> Released { get; } = new();

    public Task<CarAvailabilityResponseDto?> CheckAvailabilityAsync(int carId, DateTime start, DateTime end) =>
        Task.FromResult<CarAvailabilityResponseDto?>(new CarAvailabilityResponseDto
        {
            CarId = carId, IsAvailable = true, PricePerDay = PricePerDay
        });

    public Task<CarDetailsDto?> GetCarDetailsAsync(int carId) =>
        Task.FromResult<CarDetailsDto?>(new CarDetailsDto
        {
            Id = carId, Make = "Toyota", Model = Model, Type = CarType.Compact, Location = "København"
        });

    public Task<bool> TryReserveAsync(int carId, DateTime start, DateTime end)
    {
        if (ReserveSucceeds) Reserved.Add(carId);
        return Task.FromResult(ReserveSucceeds);
    }

    // Sæt til false for at simulere, at Car Service er nede.
    public bool ReleaseSucceeds { get; set; } = true;

    public Task<bool> ReleaseAsync(int carId, DateTime start, DateTime end)
    {
        if (ReleaseSucceeds) Released.Add(carId);
        return Task.FromResult(ReleaseSucceeds);
    }
}

public class FakeUserServiceClient : IUserServiceClient
{
    public bool IsEligible { get; set; } = true;
    public string? Reason { get; set; }
    public DateTime? LastValidUntil { get; private set; }
    public string FullName { get; set; } = "Lars Pedersen";
    public string Email { get; set; } = "lars@test.dk";

    // Sæt til false for at simulere, at User Service er nede.
    public bool Available { get; set; } = true;

    public Task<CustomerContact?> GetCustomerAsync(int customerId) =>
        Task.FromResult(Available ? new CustomerContact(customerId, FullName, Email) : null);

    public Task<CustomerEligibilityDto?> CheckEligibilityAsync(int customerId, DateTime validUntil)
    {
        LastValidUntil = validUntil;
        return Task.FromResult<CustomerEligibilityDto?>(new CustomerEligibilityDto
        {
            CustomerId = customerId, IsEligible = IsEligible, Reason = Reason
        });
    }
}

public class FakeEventPublisher : IEventPublisher
{
    public List<BookingConfirmedEvent> Published { get; } = new();
    public List<BookingCancelledEvent> Cancelled { get; } = new();

    public Task PublishBookingConfirmedAsync(BookingConfirmedEvent bookingConfirmed)
    {
        Published.Add(bookingConfirmed);
        return Task.CompletedTask;
    }

    // Sæt til false for at simulere, at RabbitMQ er nede.
    public bool CancelSucceeds { get; set; } = true;

    public Task PublishBookingCancelledAsync(BookingCancelledEvent bookingCancelled)
    {
        if (!CancelSucceeds)
            throw new InvalidOperationException("RabbitMQ is down");

        Cancelled.Add(bookingCancelled);
        return Task.CompletedTask;
    }
}
