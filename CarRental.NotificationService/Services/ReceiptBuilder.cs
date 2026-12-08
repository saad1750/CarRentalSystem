using System.Globalization;
using CarRental.Shared.Events;

namespace CarRental.NotificationService.Services;

// Laver selve kvitteringen ud fra BookingConfirmedEvent (+ kundens navn og bilens navn, hvis de kunne slås op).
// Dansk talformat sættes manuelt, så resultatet er det samme uanset serverens sprogindstilling.
public static class ReceiptBuilder
{
    private static readonly NumberFormatInfo DanishNumbers = new()
    {
        NumberDecimalSeparator = ",",
        NumberGroupSeparator = "."
    };

    public static string Subject(BookingConfirmedEvent booking) =>
        $"Kvittering for din booking #{booking.BookingId}";

    public static string Body(BookingConfirmedEvent booking, string? customerName, string? carName)
    {
        var greeting = string.IsNullOrWhiteSpace(customerName) ? "Hej" : $"Hej {customerName}";
        var car = string.IsNullOrWhiteSpace(carName) ? $"Bil nr. {booking.CarId}" : carName;

        return $"""
            {greeting},

            Tak for din booking. Din betaling er modtaget, og bookingen er bekræftet.

            KVITTERING
            Bookingnummer:  #{booking.BookingId}
            Bil:            {car}
            Afhentning:     {FormatDate(booking.StartDate)}{Place(booking.PickupLocation)}
            Aflevering:     {FormatDate(booking.EndDate)}
            Betalt i alt:   {FormatPrice(booking.TotalPrice)}

            Husk dit kørekort og billed-ID, når du henter bilen.
            Du kan annullere gratis indtil 48 timer før afhentning.

            Venlig hilsen
            Car Rental
            """;
    }

    public static string FormatPrice(decimal amount) => $"{amount.ToString("#,##0.00", DanishNumbers)} kr.";

    // Booking Service gemmer tider i UTC (afhentning og aflevering er kl. 10 dansk tid).
    // Vises i dansk tid, fx "11-01-2027 kl. 10:00". En dato uden klokkeslæt vises kun som dato.
    public static string FormatDate(DateTime date)
    {
        if (date.TimeOfDay == TimeSpan.Zero && date.Kind != DateTimeKind.Utc)
            return date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);

        return ToDanishTime(date).ToString("dd-MM-yyyy 'kl.' HH:mm", CultureInfo.InvariantCulture);
    }

    private static string Place(string? location) => string.IsNullOrWhiteSpace(location) ? "" : $", {location}";

    private static DateTime ToDanishTime(DateTime utc)
    {
        try
        {
            var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Copenhagen");
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);
        }
        catch (TimeZoneNotFoundException)
        {
            return utc; // fx en minimal container uden tidszonedata
        }
    }
}
