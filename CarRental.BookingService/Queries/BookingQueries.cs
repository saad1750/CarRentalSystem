using CarRental.BookingService.Data;
using CarRental.BookingService.Models;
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
    private const int MaxPageSize = 100;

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

    public async Task<List<BookingView>> GetCustomerHistoryAsync(int customerId)
    {
        var bookings = await _db.Bookings.AsNoTracking()
            .Where(b => b.CustomerId == customerId)
            .OrderByDescending(b => b.CreatedAt)
            .ThenByDescending(b => b.Id)
            .ToListAsync();

        return bookings.Select(BookingView.From).ToList();
    }

    public async Task<List<BookingView>> SearchAsync(BookingFilter filter)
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

        var page = Math.Max(filter.Page, 1);
        var pageSize = Math.Clamp(filter.PageSize, 1, MaxPageSize);

        var bookings = await query
            .OrderByDescending(b => b.StartDate)
            .ThenBy(b => b.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return bookings.Select(BookingView.From).ToList();
    }
}
