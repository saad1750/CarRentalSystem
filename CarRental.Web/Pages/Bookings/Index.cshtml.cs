using System.Security.Claims;
using CarRental.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CarRental.Web.Pages.Bookings;

// Mine bookinger: historik og annullering (REST til Booking Service).
// Annullering af en betalt booking starter refund i Payment Service (saga via RabbitMQ).
[Authorize]
public class IndexModel : PageModel
{
    private readonly BookingApiClient _bookings;

    public IndexModel(BookingApiClient bookings)
    {
        _bookings = bookings;
    }

    public List<BookingInfo> Bookings { get; private set; } = new();
    public string? Message { get; private set; }
    public string? Error { get; private set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        await LoadAsync(ct);
    }

    public async Task<IActionResult> OnPostCancelAsync(int bookingId, CancellationToken ct)
    {
        var result = await _bookings.CancelAsync(bookingId, ct);
        if (result.Booking is null)
            Error = result.Error;
        else
            Message = result.Booking.CancellationFee is > 0
                ? $"Booking {bookingId} er annulleret med et gebyr på {result.Booking.CancellationFee:N2} kr. Resten refunderes."
                : $"Booking {bookingId} er annulleret. Er den betalt, refunderes beløbet automatisk.";

        await LoadAsync(ct);
        return Page();
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var customerId))
            return;

        try
        {
            Bookings = (await _bookings.GetHistoryAsync(customerId, ct))
                .OrderByDescending(b => b.Id).ToList();
        }
        catch (HttpRequestException)
        {
            Error ??= "Kunne ikke hente dine bookinger lige nu.";
        }
    }

    public static (string Text, string Css) Describe(BookingStatus status) => status switch
    {
        BookingStatus.Pending => ("Afventer betaling", "status-pending"),
        BookingStatus.Confirmed => ("Bekræftet", "status-ok"),
        BookingStatus.CancelledFree => ("Annulleret", "status-info"),
        BookingStatus.CancelledWithFee => ("Annulleret (gebyr)", "status-info"),
        BookingStatus.PickedUp => ("Afhentet", "status-ok"),
        BookingStatus.Completed => ("Afsluttet", "status-info"),
        _ => ("Fejlet", "status-error")
    };

    public static bool CanCancel(BookingStatus s) => s is BookingStatus.Pending or BookingStatus.Confirmed;
}
