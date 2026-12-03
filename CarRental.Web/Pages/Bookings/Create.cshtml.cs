using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using CarRental.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CarRental.Web.Pages.Bookings;

// Book en bil for en periode. Efter oprettelse sendes kunden videre til betaling.
// Booking Service tjekker selv alder/kørekort (User Service) og om bilen er ledig (Car Service).
[Authorize(Roles = "Customer")]
public class CreateModel : PageModel
{
    private readonly CarApiClient _cars;
    private readonly BookingApiClient _bookings;

    public CreateModel(CarApiClient cars, BookingApiClient bookings)
    {
        _cars = cars;
        _bookings = bookings;
    }

    public class InputModel
    {
        public int CarId { get; set; }

        [Required(ErrorMessage = "Vælg startdato.")]
        [DataType(DataType.Date)]
        public DateTime? StartDate { get; set; }

        [Required(ErrorMessage = "Vælg slutdato.")]
        [DataType(DataType.Date)]
        public DateTime? EndDate { get; set; }

        // Laves én gang, når siden vises. Sendes formularen igen, får man samme booking.
        [Required]
        public string IdempotencyKey { get; set; } = string.Empty;
    }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public CarInfo? Car { get; private set; }
    public string? Error { get; private set; }

    public async Task OnGetAsync(int carId, CancellationToken ct)
    {
        Input = new InputModel
        {
            CarId = carId,
            StartDate = DateTime.Today.AddDays(3),
            EndDate = DateTime.Today.AddDays(5),
            IdempotencyKey = Guid.NewGuid().ToString()
        };
        await LoadCarAsync(ct);
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        await LoadCarAsync(ct);

        if (Input.StartDate < DateTime.Today)
            ModelState.AddModelError("Input.StartDate", "Startdatoen kan ikke ligge i fortiden.");
        if (Input.EndDate <= Input.StartDate)
            ModelState.AddModelError("Input.EndDate", "Slutdatoen skal ligge efter startdatoen.");
        if (!ModelState.IsValid)
            return Page();

        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var customerId))
        {
            Error = "Kunne ikke finde din bruger. Log ind igen.";
            return Page();
        }

        // Afhentning og aflevering kl. 10.
        var start = Input.StartDate!.Value.Date.AddHours(10);
        var end = Input.EndDate!.Value.Date.AddHours(10);

        var result = await _bookings.CreateAsync(customerId, Input.CarId, start, end, Input.IdempotencyKey, ct);
        if (!result.Ok)
        {
            Error = result.Error;
            return Page();
        }

        var booking = result.Value!;
        return RedirectToPage("/Payment/Index", new { bookingId = booking.Id, amount = booking.TotalPrice });
    }

    private async Task LoadCarAsync(CancellationToken ct)
    {
        // Car Service har ikke et "hent én bil"-endpoint, så vi finder den blandt de ledige.
        var cars = await _cars.SearchAsync(null, null, ct);
        Car = cars.Value?.FirstOrDefault(c => c.Id == Input.CarId);
    }
}
