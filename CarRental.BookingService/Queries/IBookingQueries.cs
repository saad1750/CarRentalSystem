using CarRental.Shared.DTOs;

namespace CarRental.BookingService.Queries;

// CQRS: læsesiden af Booking Service. Kun forespørgsler, ingen ændringer.
// Ændringer (opret, annuller, bekræft, saga) ligger i IBookingService (kommandosiden).
public interface IBookingQueries
{
    // Én booking. Null hvis den ikke findes.
    Task<BookingView?> GetBookingAsync(int bookingId);

    // Krav: en kundes booking-historik, nyeste først, én side ad gangen.
    Task<PagedResult<BookingView>> GetCustomerHistoryAsync(int customerId, int page = 1, int pageSize = PagedResult<BookingView>.DefaultPageSize);

    // Personale: oversigt med filtre og sider.
    Task<PagedResult<BookingView>> SearchAsync(BookingFilter filter);

    // Personale: antal bookinger i hver visning (til fanerne på personalesiden).
    Task<Dictionary<string, int>> CountByViewAsync(DateTime? day = null);
}
