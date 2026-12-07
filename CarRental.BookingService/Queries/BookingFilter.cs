using CarRental.Shared.Enums;

namespace CarRental.BookingService.Queries;

// Filtre til personalets oversigt over bookinger. Alle felter er valgfrie.
// From/To finder bookinger, der overlapper perioden.
public record BookingFilter(
    BookingStatus? Status = null,
    int? CustomerId = null,
    int? CarId = null,
    DateTime? From = null,
    DateTime? To = null,
    int Page = 1,
    int PageSize = 20);
