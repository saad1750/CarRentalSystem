namespace CarRental.BookingService.Queries;

// CQRS: læsesiden af Booking Service. Kun forespørgsler, ingen ændringer.
// Ændringer (opret, annuller, bekræft, saga) ligger i IBookingService (kommandosiden).
public interface IBookingQueries
{
    // Én booking. Null hvis den ikke findes.
    Task<BookingView?> GetBookingAsync(int bookingId);

    // Krav: en kundes booking-historik, nyeste først.
    Task<List<BookingView>> GetCustomerHistoryAsync(int customerId);

    // Personale: oversigt med filtre og sider.
    Task<List<BookingView>> SearchAsync(BookingFilter filter);
}
