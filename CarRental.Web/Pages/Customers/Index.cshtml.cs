using CarRental.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CarRental.Web.Pages.Customers;

// Kunder (kun Admin/Employee): se kunder og deres bookinger, bekræft afhentning og aflevering.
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

    // Side i kundens bookinger (?p=2). Booking Service sender kun den viste side.
    [BindProperty(SupportsGet = true, Name = "p")] public int PageNumber { get; set; } = 1;
    public const int PageSize = 10;

    public List<CustomerInfo> Customers { get; private set; } = new();
    public CustomerInfo? Selected { get; private set; }
    public PagedList<BookingInfo> Bookings { get; private set; } = PagedList<BookingInfo>.Empty(PageSize);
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
        try
        {
            Bookings = await _bookings.GetHistoryAsync(CustomerId.Value, Math.Max(PageNumber, 1), PageSize, ct);
        }
        catch (HttpRequestException)
        {
            Error ??= "Kunne ikke hente kundens bookinger lige nu.";
        }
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
            _ => (new BookingCallResult(null, "Ukendt handling."), "")
        };

        if (result.Booking is not null)
            Message = $"Booking {bookingId} er {done}.";
        else
            ActionError = result.Error;

        return RedirectToPage(new { customerId = CustomerId, p = PageNumber });
    }
}
