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

// Flåde: Admin og medarbejdere ser hele flåden (også reserverede, udlejede og biler på værksted).
// Kun Admin kan tilføje, rette og fjerne biler – Car Service kræver også Admin-rollen.
[Authorize(Roles = "Admin,Employee")]
public class IndexModel : PageModel
{
    // Medarbejdere ser kun listen; formular og knapper vises kun for Admin.
    public bool CanEdit => User.IsInRole("Admin");

    private readonly CarApiClient _cars;

    public IndexModel(CarApiClient cars)
    {
        _cars = cars;
    }

    [BindProperty]
    public CarInput Input { get; set; } = new();

    public List<CarInfo> Cars { get; private set; } = new();
    public string? Error { get; private set; }

    [TempData] public string? Message { get; set; }
    [TempData] public string? ActionError { get; set; }

    public async Task OnGetAsync(CancellationToken ct) => await LoadAsync(ct);

    public async Task<IActionResult> OnPostAddAsync(CancellationToken ct)
    {
        if (!CanEdit)
            return Forbid();

        if (!ModelState.IsValid)
        {
            await LoadAsync(ct);
            return Page();
        }

        Input.Id = 0;
        var result = await _cars.AddAsync(Input.ToCar(), ct);
        if (result.Ok)
            Message = $"{result.Value!.Make} {result.Value.Model} er tilføjet (id {result.Value.Id}).";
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
            Message = $"Bil {carId} er fjernet (tombstone – historikken bevares).";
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
    }
}
