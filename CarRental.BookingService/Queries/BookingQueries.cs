using CarRental.BookingService.Data;
using CarRental.BookingService.Models;
using CarRental.Shared.DTOs;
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

    public BookingQueries(BookingDbContext db)
    {
        _db = db;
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
        IQueryable<Booking> query = _db.Bookings.AsNoTracking();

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

        var ordered = query
            .OrderByDescending(b => b.StartDate)
            .ThenBy(b => b.Id);

        return ToPageAsync(ordered, filter.Page, filter.PageSize);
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
