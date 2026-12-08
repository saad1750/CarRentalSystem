namespace CarRental.BookingService.Services;

// Udlejningen har lukket om søndagen (se åbningstiderne på hjemmesiden), så en bil kan
// hverken hentes eller afleveres på en søndag.
//
// Afhentning og aflevering er kl. 10 dansk tid (= 08:00 eller 09:00 UTC), så UTC-datoen er
// altid den samme dag som den danske. Derfor kan ugedagen læses direkte på UTC-tidspunktet.
public class OpeningHours
{
    public const string ClosedMessage = "Pickup and return are not possible on Sundays (closed).";

    public virtual bool IsOpen(DateTime utc) => utc.ToUniversalTime().DayOfWeek != DayOfWeek.Sunday;
}
