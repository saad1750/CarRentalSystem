using System.Security.Claims;
using CarRental.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CarRental.Web.Pages.Bookings;

// Kundens booking-historik med mulighed for at betale og annullere.
[Authorize(Roles = "Customer")]
public class IndexModel : PageModel
{
    private readonly BookingApiClient _bookings;

    public IndexModel(BookingApiClient bookings)
    {
        _bookings = bookings;
    }

    public List<BookingInfo> Bookings { get; private set; } = new();
    public string? Error { get; private set; }

    [TempData] public string? Message { get; set; }
    [TempData] public string? ActionError { get; set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var customerId))
        {
            Error = "Kunne ikke finde din bruger. Log ind igen.";
            return;
        }

        var result = await _bookings.GetHistoryAsync(customerId, ct);
        Bookings = (result.Value ?? new()).OrderByDescending(b => b.CreatedAt).ToList();
        Error = result.Error;
    }

    public async Task<IActionResult> OnPostCancelAsync(int bookingId, CancellationToken ct)
    {
        var result = await _bookings.CancelAsync(bookingId, ct);
        if (result.Ok)
        {
            var fee = result.Value!.CancellationFee;
            Message = fee is > 0
                ? $"Booking {bookingId} er annulleret. Gebyr: {Labels.Kr2(fee.Value)}"
                : $"Booking {bookingId} er annulleret uden gebyr.";
        }
        else
        {
            ActionError = result.Error;
        }

        return RedirectToPage();
    }
}
