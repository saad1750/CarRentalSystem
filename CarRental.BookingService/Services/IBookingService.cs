using CarRental.BookingService.Models;

namespace CarRental.BookingService.Services;

public interface IBookingService
{
    // Krav: booking af bil for en valgt periode.
    // Med en idempotencyKey giver samme request flere gange kun én booking.
    Task<BookingResult> CreateBookingAsync(int customerId, int carId, DateTime startDate, DateTime endDate,
        string? idempotencyKey = null);

    // Krav: annullering af booking.
    // requestedByCustomerId: kundens id, når en kunde annullerer (må kun annullere sine egne).
    // null = personale (Admin/Employee), som må annullere alle.
    Task<BookingResult> CancelBookingAsync(int bookingId, int? requestedByCustomerId = null);

    // Krav: tjek om booking allerede findes.
    Task<bool> HasOverlappingBookingAsync(int customerId, int carId, DateTime startDate, DateTime endDate);

    // Krav: se booking-historik.
    Task<List<Booking>> GetBookingHistoryAsync(int customerId);

    // Personalets overblik: alle bookinger filtreret på visning, søgning og dato – side for side (paginering).
    Task<PagedResult<Booking>> SearchBookingsAsync(BookingQuery query);

    // Antal bookinger i hver visning (til fanerne på personalesiden).
    Task<Dictionary<string, int>> CountBookingsByViewAsync(DateTime dayUtc, DateTime nowUtc);

    // Kaldes når Payment Service melder gennemført betaling (payment.succeeded).
    // Commutative: giver samme slutresultat uanset rækkefølgen af betalings-events.
    Task<BookingResult> ConfirmBookingAsync(int bookingId, int? paymentId = null);

    // Kaldes hvis Payment Service melder fejlet betaling (saga-kompensation).
    // Commutative: ignoreres, hvis betalingen allerede er modtaget.
    Task HandlePaymentFailedAsync(int bookingId, string? reason = null, int? paymentId = null);

    // Saga: opgiver ventende bookinger, hvis betalingsfrist er overskredet. Returnerer antal.
    Task<int> ExpireOverdueBookingsAsync(DateTime now);

    // Saga: prøver igen at frigive biler, hvor Car Service ikke svarede. Returnerer antal frigivet.
    Task<int> RetryCarReleasesAsync();

    // Personale-funktioner.
    Task<BookingResult> ConfirmPickupAsync(int bookingId);
    Task<BookingResult> RegisterReturnAsync(int bookingId);
}

// Visninger på personalesiden:
//   pickups  = skal hentes på dagen (Pending/Confirmed med start den dag)
//   returns  = skal afleveres på dagen (PickedUp med slut den dag)
//   active   = bilen er ude hos kunden nu (PickedUp)
//   overdue  = skulle være afleveret, men er ikke (PickedUp med slut før nu)
//   all      = alle bookinger, nyeste først
public static class BookingViews
{
    public const string Pickups = "pickups";
    public const string Returns = "returns";
    public const string Active = "active";
    public const string Overdue = "overdue";
    public const string All = "all";

    public static readonly string[] Names = { Pickups, Returns, Active, Overdue, All };
}

// Search matcher bookingnummer eller bil (mærke/model). CustomerIds tilføjer kunder, som
// frontenden har fundet på navn/email (navne ligger i User Service, ikke her).
public record BookingQuery(
    string View,
    DateTime DayUtc,
    DateTime NowUtc,
    string? Search = null,
    IReadOnlyCollection<int>? CustomerIds = null,
    int Page = 1,
    int PageSize = 20);

public record PagedResult<T>(List<T> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => PageSize <= 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
}

// Generisk resultat fra alle BookingService-metoder.
// IsReplay: bookingen fandtes allerede for denne Idempotency-Key og er bare sendt igen.
// IsConflict: Idempotency-Key er allerede brugt til en anden request.
// IsForbidden: brugeren må ikke ændre denne booking (fx en anden kundes) – giver 403.
public record BookingResult(bool Success, string? Error, Booking? Booking, bool IsReplay = false, bool IsConflict = false,
    bool IsForbidden = false);
