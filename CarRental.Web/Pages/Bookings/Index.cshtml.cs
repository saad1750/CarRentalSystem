using System.Security.Claims;
using CarRental.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CarRental.Web.Pages.Bookings;

// Mine bookinger: historik og annullering (REST til Booking Service).
// Annullering af en betalt booking starter refund i Payment Service (saga via RabbitMQ).
[Authorize(Roles = "Customer")]
public class IndexModel : PageModel
{
    private readonly BookingApiClient _bookings;

    public IndexModel(BookingApiClient bookings)
    {
        _bookings = bookings;
    }

    // Side i historikken (?p=2). Booking Service sender kun den viste side, nyeste først.
    [BindProperty(SupportsGet = true, Name = "p")] public int PageNumber { get; set; } = 1;
    public const int PageSize = 10;

    public PagedList<BookingInfo> Bookings { get; private set; } = PagedList<BookingInfo>.Empty(PageSize);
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
        {
            Error = result.Error;
            await LoadAsync(ct);
            return Page();
        }

        // Post/Redirect/Get: beskeden vises som en "toast" efter redirect (se Shared/_Toast.cshtml).
        TempData["Toast"] = result.Booking.CancellationFee is > 0
            ? $"Booking {bookingId} er annulleret med et gebyr på {Labels.Kr2(result.Booking.CancellationFee.Value)}. Resten refunderes."
            : $"Booking {bookingId} er annulleret. Er den betalt, refunderes beløbet automatisk.";
        return RedirectToPage(new { p = PageNumber });
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var customerId))
            return;

        try
        {
            Bookings = await _bookings.GetHistoryAsync(customerId, Math.Max(PageNumber, 1), PageSize, ct);
        }
        catch (HttpRequestException)
        {
            Error ??= "Kunne ikke hente dine bookinger lige nu.";
        }
    }

    public static bool CanCancel(BookingStatus s) => s is BookingStatus.Pending or BookingStatus.Confirmed;
}
