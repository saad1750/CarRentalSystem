using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using CarRental.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CarRental.Web.Pages.Bookings;

// Opret booking (REST til Booking Service). Efter oprettelse sendes kunden til betalingssiden.
// Booking Service tjekker selv alder/kørekort (User Service) og reserverer bilen (Car Service).
[Authorize(Roles = "Customer")]
public class CreateModel : PageModel
{
    private readonly BookingApiClient _bookings;
    private readonly CarApiClient _cars;

    public CreateModel(BookingApiClient bookings, CarApiClient cars)
    {
        _bookings = bookings;
        _cars = cars;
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
    public CarInfo? Car { get; private set; }
    public string? Error { get; private set; }

    // start/end kommer fra bilsøgningen, hvis kunden søgte på datoer.
    public async Task OnGetAsync(int carId, DateTime? start, DateTime? end, CancellationToken ct)
    {
        var validPeriod = start is not null && end is not null && end > start && start.Value.Date >= DateTime.Today;
        // Forslag uden datoer: om en uge i tre dage – flyttet, så ingen af dagene er en søndag.
        var suggestedStart = SiteInfo.NextOpenDay(DateTime.Today.AddDays(7));
        Input = new InputModel
        {
            CarId = carId,
            StartDate = validPeriod ? start!.Value.Date : suggestedStart,
            EndDate = validPeriod ? end!.Value.Date : SiteInfo.NextOpenDay(suggestedStart.AddDays(3)),
            IdempotencyKey = Guid.NewGuid().ToString()
        };
        await LoadCarAsync(ct);
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        await LoadCarAsync(ct);

        if (Input.StartDate.Date < DateTime.Today)
            ModelState.AddModelError("Input.StartDate", "Startdatoen kan ikke ligge i fortiden.");
        if (Input.EndDate <= Input.StartDate)
            ModelState.AddModelError("Input.EndDate", "Slutdato skal være efter startdato.");
        if (SiteInfo.IsClosed(Input.StartDate))
            ModelState.AddModelError("Input.StartDate", SiteInfo.ClosedDayMessage);
        if (SiteInfo.IsClosed(Input.EndDate))
            ModelState.AddModelError("Input.EndDate", SiteInfo.ClosedDayMessage);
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
        return RedirectToPage("/Payment/Index", new { bookingId = result.Booking.Id });
    }

    // Bilens oplysninger til venstre på siden (REST: GET /api/v1/cars/{id}).
    private async Task LoadCarAsync(CancellationToken ct)
    {
        var result = await _cars.GetByIdAsync(Input.CarId, ct);
        Car = result.Value;
    }
}
