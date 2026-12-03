using CarRental.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CarRental.Web.Pages.Admin.Cars;

// Admin: ret en bil, fx pris, lokation eller send den på værksted.
[Authorize(Roles = "Admin")]
public class EditModel : PageModel
{
    private readonly CarApiClient _cars;

    public EditModel(CarApiClient cars)
    {
        _cars = cars;
    }

    [BindProperty]
    public CarInput Input { get; set; } = new();

    public string? Error { get; private set; }

    public async Task<IActionResult> OnGetAsync(int id, CancellationToken ct)
    {
        var result = await _cars.SearchAsync(null, null, ct);
        var car = result.Value?.FirstOrDefault(c => c.Id == id);
        if (car is null)
        {
            TempData["ActionError"] = result.Error ?? $"Bil {id} findes ikke eller er ikke ledig.";
            return RedirectToPage("/Admin/Cars/Index");
        }

        Input = CarInput.From(car);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (!ModelState.IsValid)
            return Page();

        var result = await _cars.UpdateAsync(Input.ToCar(), ct);
        if (!result.Ok)
        {
            Error = result.Error;
            return Page();
        }

        TempData["Message"] = $"Bil {Input.Id} er opdateret.";
        return RedirectToPage("/Admin/Cars/Index");
    }
}
