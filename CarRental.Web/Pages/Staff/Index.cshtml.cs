using CarRental.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CarRental.Web.Pages.Staff;

// Personale (Admin/Employee): se kunder og deres bookinger, bekræft afhentning og aflevering.
[Authorize(Roles = "Admin,Employee")]
public class IndexModel : PageModel
{
    private readonly UserApiClient _users;
    private readonly BookingApiClient _bookings;

    public IndexModel(UserApiClient users, BookingApiClient bookings)
    {
        _users = users;
        _bookings = bookings;
    }

    [BindProperty(SupportsGet = true)]
    public int? CustomerId { get; set; }

    public List<CustomerInfo> Customers { get; private set; } = new();
    public CustomerInfo? Selected { get; private set; }
    public List<BookingInfo> Bookings { get; private set; } = new();
    public string? Error { get; private set; }

    [TempData] public string? Message { get; set; }
    [TempData] public string? ActionError { get; set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        var customers = await _users.GetAllCustomersAsync(ct);
        Customers = (customers.Value ?? new()).OrderBy(c => c.FullName).ToList();
        Error = customers.Error;

        if (CustomerId is not > 0)
            return;

        Selected = Customers.FirstOrDefault(c => c.Id == CustomerId);
        var history = await _bookings.GetHistoryAsync(CustomerId.Value, ct);
        Bookings = (history.Value ?? new()).OrderByDescending(b => b.StartDate).ToList();
        Error ??= history.Error;
    }

    // command: "confirm", "pickup", "return" eller "cancel".
    public async Task<IActionResult> OnPostActionAsync(int bookingId, string command, CancellationToken ct)
    {
        var (result, done) = command switch
        {
            "confirm" => (await _bookings.ConfirmAsync(bookingId, ct), "bekræftet"),
            "pickup" => (await _bookings.PickupAsync(bookingId, ct), "registreret som afhentet"),
            "return" => (await _bookings.ReturnAsync(bookingId, ct), "registreret som afleveret"),
            "cancel" => (await _bookings.CancelAsync(bookingId, ct), "annulleret"),
            _ => (ApiResult<BookingInfo>.Fail("Ukendt handling."), "")
        };

        if (result.Ok)
            Message = $"Booking {bookingId} er {done}.";
        else
            ActionError = result.Error;

        return RedirectToPage(new { customerId = CustomerId });
    }
}
