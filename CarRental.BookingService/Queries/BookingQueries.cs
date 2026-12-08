using CarRental.BookingService.Data;
using CarRental.BookingService.Models;
using CarRental.Shared.DTOs;
using CarRental.Shared.Enums;
using Microsoft.EntityFrameworkCore;

namespace CarRental.BookingService.Queries;

// CQRS: læsesiden. Læser fra samme database som kommandosiden, men:
//  - altid AsNoTracking: EF Core holder ikke styr på ændringer, så læsning er billigere,
//    og læsesiden kan aldrig komme til at gemme noget,
//  - returnerer BookingView (læsemodellen) i stedet for entiteten Booking,
//  - kan senere flyttes til en læse-replika af databasen eller en cache uden at
//    kommandosiden skal ændres (se README, afsnittet CQRS).
public class BookingQueries : IBookingQueries
{
    private readonly BookingDbContext _db;
    private readonly TimeProvider _time;

    // TimeProvider: "nu" kan sættes fast i tests (forsinkede bookinger afhænger af tidspunktet).
    public BookingQueries(BookingDbContext db, TimeProvider? time = null)
    {
        _db = db;
        _time = time ?? TimeProvider.System;
    }

    public async Task<BookingView?> GetBookingAsync(int bookingId)
    {
        var booking = await _db.Bookings.AsNoTracking().FirstOrDefaultAsync(b => b.Id == bookingId);
        return booking is null ? null : BookingView.From(booking);
    }

    public Task<PagedResult<BookingView>> GetCustomerHistoryAsync(
        int customerId, int page = 1, int pageSize = PagedResult<BookingView>.DefaultPageSize)
    {
        var query = _db.Bookings.AsNoTracking()
            .Where(b => b.CustomerId == customerId)
            .OrderByDescending(b => b.CreatedAt)
            .ThenByDescending(b => b.Id);

        return ToPageAsync(query, page, pageSize);
    }

    public Task<PagedResult<BookingView>> SearchAsync(BookingFilter filter)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        IQueryable<Booking> query = ApplyView(_db.Bookings.AsNoTracking(), filter.View, DayOf(filter.Day, now), now);

        if (filter.Status is not null)
            query = query.Where(b => b.Status == filter.Status);
        if (filter.CustomerId is not null)
            query = query.Where(b => b.CustomerId == filter.CustomerId);
        if (filter.CarId is not null)
            query = query.Where(b => b.CarId == filter.CarId);
        if (filter.From is not null)
            query = query.Where(b => b.EndDate > filter.From);
        if (filter.To is not null)
            query = query.Where(b => b.StartDate < filter.To);

        // Søgning: bookingnummer (fx "7" eller "#7") eller bil – eller en af de kunder, frontenden fandt på navn.
        var customerIds = filter.CustomerIds ?? Array.Empty<int>();
        if (!string.IsNullOrWhiteSpace(filter.Search) || customerIds.Length > 0)
        {
            var text = (filter.Search ?? string.Empty).Trim().ToLower();
            var id = int.TryParse(text.TrimStart('#'), out var n) ? n : -1;

            query = query.Where(b =>
                (text != "" && (b.Id == id || b.CarMake.ToLower().Contains(text) || b.CarModel.ToLower().Contains(text)))
                || customerIds.Contains(b.CustomerId));
        }

        // Dagens lister i den rækkefølge, kunderne kommer; "alle" nyeste først; ellers efter startdato.
        var ordered = filter.View switch
        {
            BookingViews.Pickups or BookingViews.Upcoming => query.OrderBy(b => b.StartDate).ThenBy(b => b.Id),
            BookingViews.Returns or BookingViews.Active or BookingViews.Overdue => query.OrderBy(b => b.EndDate).ThenBy(b => b.Id),
            BookingViews.All => query.OrderByDescending(b => b.Id),
            _ => query.OrderByDescending(b => b.StartDate).ThenBy(b => b.Id)
        };

        return ToPageAsync(ordered, filter.Page, filter.PageSize);
    }

    public async Task<Dictionary<string, int>> CountByViewAsync(DateTime? day = null)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        var counts = new Dictionary<string, int>();
        foreach (var view in BookingViews.Names)
            counts[view] = await ApplyView(_db.Bookings.AsNoTracking(), view, DayOf(day, now), now).CountAsync();
        return counts;
    }

    private static DateTime DayOf(DateTime? day, DateTime now) =>
        DateTime.SpecifyKind((day ?? now).Date, DateTimeKind.Utc);

    private static IQueryable<Booking> ApplyView(IQueryable<Booking> bookings, string? view, DateTime dayUtc, DateTime nowUtc)
    {
        var dayStart = dayUtc.Date;
        var dayEnd = dayStart.AddDays(1);

        return view switch
        {
            BookingViews.Pickups => bookings.Where(b =>
                (b.Status == BookingStatus.Pending || b.Status == BookingStatus.Confirmed)
                && b.StartDate >= dayStart && b.StartDate < dayEnd),
            BookingViews.Returns => bookings.Where(b =>
                b.Status == BookingStatus.PickedUp && b.EndDate >= dayStart && b.EndDate < dayEnd),
            BookingViews.Active => bookings.Where(b => b.Status == BookingStatus.PickedUp),
            BookingViews.Overdue => bookings.Where(b => b.Status == BookingStatus.PickedUp && b.EndDate < nowUtc),
            BookingViews.Upcoming => bookings.Where(b =>
                (b.Status == BookingStatus.Pending || b.Status == BookingStatus.Confirmed) && b.EndDate > nowUtc),
            _ => bookings // "all" eller ingen visning: kun de andre filtre
        };
    }

    // Sidevisning i databasen: COUNT + LIMIT/OFFSET, så kun den viste side hentes.
    private static async Task<PagedResult<BookingView>> ToPageAsync(IOrderedQueryable<Booking> query, int page, int pageSize)
    {
        (page, pageSize) = PagedResult<BookingView>.Normalize(page, pageSize);

        var total = await query.CountAsync();
        var bookings = await query
            .Skip(PagedResult<BookingView>.Skip(page, pageSize))
            .Take(pageSize)
            .ToListAsync();

        return new PagedResult<BookingView>
        {
            Items = bookings.Select(BookingView.From).ToList(),
            Page = page,
            PageSize = pageSize,
            TotalCount = total
        };
    }
}
