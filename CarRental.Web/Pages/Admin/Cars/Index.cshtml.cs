using System.ComponentModel.DataAnnotations;
using CarRental.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CarRental.Web.Pages.Admin.Cars;

// Formular-felter til at oprette og rette en bil (bruges af Index og Edit).
public class CarInput
{
    public int Id { get; set; }

    [Required(ErrorMessage = "Skriv mærke.")]
    public string Make { get; set; } = string.Empty;

    [Required(ErrorMessage = "Skriv model.")]
    public string Model { get; set; } = string.Empty;

    public CarType Type { get; set; } = CarType.Economy;

    [Range(1, 9, ErrorMessage = "1–9 pladser.")]
    public int PassengerCapacity { get; set; } = 5;

    [Range(typeof(decimal), "1", "100000", ParseLimitsInInvariantCulture = true, ErrorMessage = "Prisen skal være større end 0.")]
    public decimal PricePerDay { get; set; } = 400;

    [Required(ErrorMessage = "Skriv lokation.")]
    public string Location { get; set; } = string.Empty;

    public CarStatus Status { get; set; } = CarStatus.Available;

    public CarInfo ToCar() =>
        new(Id, Make.Trim(), Model.Trim(), Type, PassengerCapacity, PricePerDay, Location.Trim(), Status);

    public static CarInput From(CarInfo c) => new()
    {
        Id = c.Id, Make = c.Make, Model = c.Model, Type = c.Type, PassengerCapacity = c.PassengerCapacity,
        PricePerDay = c.PricePerDay, Location = c.Location, Status = c.Status
    };
}

// Hvad flådesiden viser for en bil. Udlejet regnes ud fra bookingerne (en booking er "Afhentet"),
// så det altid passer med "Udlevering og aflevering". Værksted er bilens egen status i Car Service.
public enum FleetState { Available, Rented, Maintenance }

// Flåde: Admin og medarbejdere ser hele flåden (også udlejede og biler på værksted).
// Kun Admin kan tilføje, rette og fjerne biler – Car Service kræver også Admin-rollen.
[Authorize(Roles = "Admin,Employee")]
public class IndexModel : PageModel
{
    // Medarbejdere ser kun listen; formular og knapper vises kun for Admin.
    public bool CanEdit => User.IsInRole("Admin");

    private readonly CarApiClient _cars;
    private readonly BookingApiClient _bookings;
    private readonly UserApiClient _users;

    public IndexModel(CarApiClient cars, BookingApiClient bookings, UserApiClient users)
    {
        _cars = cars;
        _bookings = bookings;
        _users = users;
    }

    [BindProperty]
    public CarInput Input { get; set; } = new();

    public List<CarInfo> Cars { get; private set; } = new();
    public string? Error { get; private set; }

    [TempData] public string? Message { get; set; }
    [TempData] public string? ActionError { get; set; }

    // "add": boksen "Tilføj bil" åbnes igen, fordi formularen havde fejl.
    public string? OpenDialog { get; private set; }

    // Bilens nuværende udlejning (booking "Afhentet") og næste booking, der ikke er hentet endnu.
    public Dictionary<int, BookingInfo> Current { get; private set; } = new();
    public Dictionary<int, BookingInfo> Next { get; private set; } = new();
    public Dictionary<int, CustomerInfo> Customers { get; private set; } = new();

    public FleetState StateOf(CarInfo car) =>
        car.Status == CarStatus.InMaintenance ? FleetState.Maintenance
        : Current.ContainsKey(car.Id) ? FleetState.Rented
        : FleetState.Available;

    public BookingInfo? CurrentOf(CarInfo car) => Current.GetValueOrDefault(car.Id);
    public BookingInfo? NextOf(CarInfo car) => Next.GetValueOrDefault(car.Id);
    public string CustomerName(BookingInfo b) => Customers.GetValueOrDefault(b.CustomerId)?.FullName ?? $"kunde {b.CustomerId}";

    // Antal biler pr. tilstand til oversigten øverst.
    public int CountOf(FleetState state) => Cars.Count(c => StateOf(c) == state);

    public static string Label(FleetState state) => state switch
    {
        FleetState.Rented => "Udlejet",
        FleetState.Maintenance => "På værksted",
        _ => "Ledig"
    };

    public async Task OnGetAsync(CancellationToken ct) => await LoadAsync(ct);

    public async Task<IActionResult> OnPostAddAsync(CancellationToken ct)
    {
        if (!CanEdit)
            return Forbid();

        if (!ModelState.IsValid)
        {
            OpenDialog = "add";
            await LoadAsync(ct);
            return Page();
        }

        Input.Id = 0;
        var result = await _cars.AddAsync(Input.ToCar(), ct);
        if (result.Ok)
            TempData["Toast"] = $"{result.Value!.Make} {result.Value.Model} er tilføjet (id {result.Value.Id}).";
        else
            ActionError = result.Error;

        return RedirectToPage();
    }

    // Ret bil fra boksen på siden (samme felter som Edit-siden).
    public async Task<IActionResult> OnPostUpdateAsync(CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            ActionError = "Bilen blev ikke gemt: " + string.Join(" ", ModelState.Values
                .SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
            return RedirectToPage();
        }

        var result = await _cars.UpdateAsync(Input.ToCar(), ct);
        if (result.Ok)
            TempData["Toast"] = $"{Input.Make} {Input.Model} er opdateret.";
        else
            ActionError = result.Error;

        return RedirectToPage();
    }

    // Admin og medarbejdere (krav: personale opdaterer bilens status). Car Service tillader kun
    // Available (i drift) og InMaintenance (på værksted).
    public async Task<IActionResult> OnPostStatusAsync(int carId, CarStatus status, CancellationToken ct)
    {
        var result = await _cars.SetStatusAsync(carId, status, ct);
        if (result.Ok)
            TempData["Toast"] = status == CarStatus.InMaintenance
                ? $"{result.Value!.Make} {result.Value.Model} er sat på værksted og kan ikke bookes."
                : $"{result.Value!.Make} {result.Value.Model} er i drift igen og kan bookes.";
        else
            ActionError = result.Error;

        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteAsync(int carId, CancellationToken ct)
    {
        if (!CanEdit)
            return Forbid();

        var result = await _cars.DeleteAsync(carId, ct);
        if (result.Ok)
            TempData["Toast"] = $"Bil {carId} er fjernet. Historikken bevares (tombstone).";
        else
            ActionError = result.Error;

        return RedirectToPage();
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        // Hele flåden via GraphQL (cars(onlyAvailable: false)), også udlejede og biler på værksted.
        var result = await _cars.GetAllAsync(ct);
        Cars = result.Value ?? new();
        Error = result.Error;

        // Udlejet/næste booking fra Booking Service, kundenavne fra User Service.
        // Er en af dem nede, vises flåden stadig – bare uden udlejningsinfo.
        try
        {
            var active = await _bookings.SearchAsync("active", null, Array.Empty<int>(), 1, 100, ct);
            var upcoming = await _bookings.SearchAsync("upcoming", null, Array.Empty<int>(), 1, 100, ct);

            Current = active.Items.GroupBy(b => b.CarId).ToDictionary(g => g.Key, g => g.First());
            // "upcoming" er sorteret med tidligste start først, så den første pr. bil er den næste.
            Next = upcoming.Items.GroupBy(b => b.CarId).ToDictionary(g => g.Key, g => g.First());
        }
        catch (HttpRequestException)
        {
            Error ??= "Kunne ikke hente bookinger, så udlejede biler vises ikke lige nu.";
        }

        var customers = await _users.GetAllCustomersAsync(ct);
        Customers = (customers.Value ?? new()).ToDictionary(c => c.Id);
    }
}
