using CarRental.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CarRental.Web.Pages.Cars;

// Søg biler (lokation og biltype) eller få en anbefaling (passagerer og maks. pris).
// Åben for alle – man skal først logge ind, når man vil booke.
[AllowAnonymous]
public class IndexModel : PageModel
{
    private readonly CarApiClient _cars;

    public IndexModel(CarApiClient cars)
    {
        _cars = cars;
    }

    [BindProperty(SupportsGet = true)] public string? Location { get; set; }
    [BindProperty(SupportsGet = true)] public CarType? Type { get; set; }
    [BindProperty(SupportsGet = true)] public int? Passengers { get; set; }
    [BindProperty(SupportsGet = true)] public decimal? MaxPrice { get; set; }

    public List<CarInfo> Cars { get; private set; } = new();
    public string? Error { get; private set; }
    public bool IsRecommendation { get; private set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        ApiResult<List<CarInfo>> result;
        if (Passengers is > 0 && MaxPrice is > 0)
        {
            IsRecommendation = true;
            result = await _cars.RecommendAsync(Passengers.Value, MaxPrice.Value, ct);
        }
        else
        {
            result = await _cars.SearchAsync(Location, Type, ct);
        }

        Cars = result.Value ?? new();
        Error = result.Error;
    }
}
