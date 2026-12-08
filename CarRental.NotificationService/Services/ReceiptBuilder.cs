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
            Afhentning:     {FormatDate(booking.StartDate)}
            Aflevering:     {FormatDate(booking.EndDate)}
            Betalt i alt:   {FormatPrice(booking.TotalPrice)}

            Venlig hilsen
            Car Rental
            """;
    }

    public static string FormatPrice(decimal amount) => $"{amount.ToString("#,##0.00", DanishNumbers)} kr.";

    public static string FormatDate(DateTime date) => date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);
}
