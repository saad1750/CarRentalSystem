using CarRental.Shared.Enums;

namespace CarRental.BookingService.Queries;

// Filtre til personalets oversigt over bookinger. Alle felter er valgfrie.
// From/To finder bookinger, der overlapper perioden.
//
// View vælger en af personalets faste visninger (se BookingViews). Day er dagen for
// "pickups"/"returns" (standard: i dag, UTC). Search matcher bookingnummer eller bil;
// CustomerIds er kunder, som frontenden har fundet på navn/email (navne ligger i User Service).
public record BookingFilter(
    BookingStatus? Status = null,
    int? CustomerId = null,
    int? CarId = null,
    DateTime? From = null,
    DateTime? To = null,
    int Page = 1,
    int PageSize = 20,
    string? View = null,
    DateTime? Day = null,
    string? Search = null,
    int[]? CustomerIds = null);

// Personalets faste visninger:
//   pickups  = skal hentes på dagen (Pending/Confirmed med start den dag)
//   returns  = skal afleveres på dagen (PickedUp med slut den dag)
//   active   = bilen er ude hos kunden nu (PickedUp)
//   overdue  = skulle være afleveret, men er ikke (PickedUp med slut før nu)
//   upcoming = booket, men ikke hentet endnu (Pending/Confirmed, ikke overstået) – til flådesiden
//   all      = alle bookinger
public static class BookingViews
{
    public const string Pickups = "pickups";
    public const string Returns = "returns";
    public const string Active = "active";
    public const string Overdue = "overdue";
    public const string Upcoming = "upcoming";
    public const string All = "all";

    public static readonly string[] Names = { Pickups, Returns, Active, Overdue, Upcoming, All };
}
