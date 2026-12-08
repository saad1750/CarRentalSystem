using CarRental.BookingService.Data;
using CarRental.BookingService.Models;
using CarRental.BookingService.Queries;
using CarRental.Shared.DTOs;
using CarRental.Shared.Enums;
using Microsoft.EntityFrameworkCore;

namespace CarRental.BookingService.Tests;

// Personalets overblik (CQRS-læsesiden, BookingQueries): visninger (dagens afhentninger/
// afleveringer, ude nu, forsinkede), søgning og paginering. "Nu" er sat fast med en TimeProvider.
[TestFixture]
public class BookingOverviewTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Today = Now.Date;
    private static int _dbCounter;

    private BookingQueries _sut = null!;
    private BookingDbContext _db = null!;

    [SetUp]
    public async Task SetUp()
    {
        var options = new DbContextOptionsBuilder<BookingDbContext>()
            .UseInMemoryDatabase($"overview-test-{Interlocked.Increment(ref _dbCounter)}")
            .Options;
        _db = new BookingDbContext(options);
        _sut = new BookingQueries(_db, new FixedTime(Now));

        _db.Bookings.AddRange(
            Booking(1, customer: 1, "Peugeot", "208", Today.AddHours(9), Today.AddDays(3), BookingStatus.Confirmed),   // hentes i dag
            Booking(2, customer: 2, "Porsche", "911 Carrera", Today.AddHours(9), Today.AddDays(2), BookingStatus.Pending), // hentes i dag (ikke betalt endnu)
            Booking(3, customer: 3, "Audi", "Q7", Today.AddDays(-3), Today.AddHours(9), BookingStatus.PickedUp),     // afleveres i dag
            Booking(4, customer: 4, "BMW", "X5", Today.AddDays(-5), Today.AddDays(-1), BookingStatus.PickedUp),      // forsinket
            Booking(5, customer: 5, "Volvo", "XC60", Today.AddDays(-1), Today.AddDays(4), BookingStatus.PickedUp),   // ude, ikke forsinket
            Booking(6, customer: 1, "Fiat", "500", Today.AddHours(9), Today.AddDays(1), BookingStatus.CancelledFree)); // annulleret: ikke med i dagens liste
        await _db.SaveChangesAsync();
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private static Booking Booking(int id, int customer, string make, string model, DateTime start, DateTime end, BookingStatus status) => new()
    {
        Id = id, CustomerId = customer, CarId = id, CarMake = make, CarModel = model, StartDate = start, EndDate = end,
        Status = status, PricePerDay = 500m, TotalPrice = 1500m, PickupLocation = "København"
    };

    private Task<PagedResult<BookingView>> Search(string view, string? search = null, int[]? customers = null, int page = 1, int pageSize = 20) =>
        _sut.SearchAsync(new BookingFilter(View: view, Search: search, CustomerIds: customers, Page: page, PageSize: pageSize));

    private sealed class FixedTime(DateTime utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utcNow, TimeSpan.Zero);
    }

    [Test]
    public async Task Pickups_AreTodaysPendingAndConfirmedBookings()
    {
        var result = await Search(BookingViews.Pickups);

        Assert.That(result.Items.Select(b => b.Id), Is.EquivalentTo(new[] { 1, 2 }));
    }

    [Test]
    public async Task Returns_AreCarsOutThatEndToday()
    {
        var result = await Search(BookingViews.Returns);

        Assert.That(result.Items.Select(b => b.Id), Is.EqualTo(new[] { 3 }));
    }

    [Test]
    public async Task Active_AreAllCarsOut_AndOverdueOnlyThoseLate()
    {
        var active = await Search(BookingViews.Active);
        var overdue = await Search(BookingViews.Overdue);

        Assert.That(active.Items.Select(b => b.Id), Is.EquivalentTo(new[] { 3, 4, 5 }));
        Assert.That(overdue.Items.Select(b => b.Id), Is.EquivalentTo(new[] { 3, 4 })); // nr. 3 skulle afleveres kl. 9, nu er kl. 12
    }

    [Test]
    public async Task Upcoming_AreBookedButNotPickedUp_EarliestFirst()
    {
        var result = await Search(BookingViews.Upcoming);

        // 1 og 2 er booket, men ikke hentet; de udlejede (3-5) og den annullerede (6) er ikke med.
        Assert.That(result.Items.Select(b => b.Id), Is.EqualTo(new[] { 1, 2 }));
    }

    [Test]
    public async Task Search_MatchesBookingNumberOrCar_OrGivenCustomers()
    {
        Assert.That((await Search(BookingViews.All, "porsche")).Items.Select(b => b.Id), Is.EqualTo(new[] { 2 }));
        Assert.That((await Search(BookingViews.All, "#4")).Items.Select(b => b.Id), Is.EqualTo(new[] { 4 }));
        Assert.That((await Search(BookingViews.All, customers: new[] { 1 })).Items.Select(b => b.Id), Is.EquivalentTo(new[] { 1, 6 }));
    }

    [Test]
    public async Task Paging_ReturnsOnePageAndTotalCount()
    {
        var page1 = await Search(BookingViews.All, page: 1, pageSize: 4);
        var page2 = await Search(BookingViews.All, page: 2, pageSize: 4);

        Assert.That(page1.TotalCount, Is.EqualTo(6));
        Assert.That(page1.TotalPages, Is.EqualTo(2));
        Assert.That(page1.Items.Select(b => b.Id), Is.EqualTo(new[] { 6, 5, 4, 3 })); // nyeste først
        Assert.That(page2.Items.Select(b => b.Id), Is.EqualTo(new[] { 2, 1 }));
    }

    [Test]
    public async Task Counts_MatchEachView()
    {
        var counts = await _sut.CountByViewAsync();

        Assert.That(counts[BookingViews.Pickups], Is.EqualTo(2));
        Assert.That(counts[BookingViews.Returns], Is.EqualTo(1));
        Assert.That(counts[BookingViews.Active], Is.EqualTo(3));
        Assert.That(counts[BookingViews.Overdue], Is.EqualTo(2));
        Assert.That(counts[BookingViews.Upcoming], Is.EqualTo(2));
        Assert.That(counts[BookingViews.All], Is.EqualTo(6));
    }
}
