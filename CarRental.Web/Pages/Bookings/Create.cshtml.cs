using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using CarRental.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CarRental.Web.Pages.Bookings;

// Opret booking (REST til Booking Service). Efter oprettelse sendes kunden til betalingssiden.
[Authorize]
public class CreateModel : PageModel
{
    private readonly BookingApiClient _bookings;

    public CreateModel(BookingApiClient bookings)
    {
        _bookings = bookings;
    }

    public class InputModel
    {
        [Required, Range(1, int.MaxValue)] public int CarId { get; set; }
        [Required(ErrorMessage = "Vælg startdato.")] [DataType(DataType.Date)] public DateTime StartDate { get; set; }
        [Required(ErrorMessage = "Vælg slutdato.")] [DataType(DataType.Date)] public DateTime EndDate { get; set; }

        // Laves én gang pr. formular: dobbeltklik/genindsendelse giver samme booking (idempotens).
        [Required] public string IdempotencyKey { get; set; } = string.Empty;
    }

    [BindProperty] public InputModel Input { get; set; } = new();
    public string? Error { get; private set; }

    public void OnGet(int carId)
    {
        Input = new InputModel
        {
            CarId = carId,
            StartDate = DateTime.Today.AddDays(7),
            EndDate = DateTime.Today.AddDays(10),
            IdempotencyKey = Guid.NewGuid().ToString()
        };
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (Input.EndDate <= Input.StartDate)
            ModelState.AddModelError("Input.EndDate", "Slutdato skal være efter startdato.");
        if (!ModelState.IsValid)
            return Page();

        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var customerId))
            return Challenge();

        // Afhentning kl. 10 lokal tid på de valgte dage.
        var start = Input.StartDate.Date.AddHours(10).ToUniversalTime();
        var end = Input.EndDate.Date.AddHours(10).ToUniversalTime();

        var result = await _bookings.CreateAsync(customerId, Input.CarId, start, end, Input.IdempotencyKey, ct);
        if (result.Booking is null)
        {
            Error = result.Error;
            return Page();
        }

        // Saga: bookingen er "Pending", indtil betalingen er gennemført.
        return RedirectToPage("/Payment/Index", new { bookingId = result.Booking.Id, amount = result.Booking.TotalPrice });
    }
}
