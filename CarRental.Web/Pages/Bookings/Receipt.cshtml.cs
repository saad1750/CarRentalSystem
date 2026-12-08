using System.Security.Claims;
using CarRental.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CarRental.Web.Pages.Bookings;

// Kvittering for en betalt booking: /Bookings/Receipt?bookingId=15
// Kunden kan altid finde den igen under "Mine bookinger" og printe den / gemme den som PDF
// med browserens print – uafhængigt af om mailen fra Notification Service er kommet frem.
// Bookingen hentes fra kundens egen historik, så en andens kvittering kan ikke åbnes.
[Authorize(Roles = "Customer")]
public class ReceiptModel : PageModel
{
    private readonly BookingApiClient _bookings;
    private readonly PaymentApiClient _payments;

    public ReceiptModel(BookingApiClient bookings, PaymentApiClient payments)
    {
        _bookings = bookings;
        _payments = payments;
    }

    public BookingInfo? Booking { get; private set; }
    public PaymentInfo? Payment { get; private set; }
    public string? Error { get; private set; }

    public async Task OnGetAsync(int bookingId, CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var customerId))
        {
            Error = "Du skal logge ind igen.";
            return;
        }

        try
        {
            // Historikken er paginéret; 100 er maks. pr. side og rigeligt til kundens egne bookinger.
            var mine = await _bookings.GetHistoryAsync(customerId, 1, 100, ct);
            Booking = mine.Items.FirstOrDefault(b => b.Id == bookingId);
        }
        catch (HttpRequestException)
        {
            Error = "Kunne ikke hente kvitteringen lige nu. Prøv igen om lidt.";
            return;
        }

        if (Booking is null)
        {
            Error = "Kvitteringen blev ikke fundet blandt dine bookinger.";
            return;
        }

        Payment = (await _payments.GetByBookingAsync(bookingId, ct)).Payment;
        if (Payment is not { Status: PaymentStatus.Succeeded or PaymentStatus.Refunded })
        {
            Payment = null;
            Error = "Der er ingen kvittering, fordi bookingen ikke er betalt.";
        }
    }

    // Bookinger der er betalt og ikke annulleret. Bruges til knappen "Kvittering" under Mine bookinger.
    public static bool HasReceipt(BookingStatus status) =>
        status is BookingStatus.Confirmed or BookingStatus.PickedUp or BookingStatus.Completed;
}
