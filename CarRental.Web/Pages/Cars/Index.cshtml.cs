using CarRental.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CarRental.Web.Pages.Cars;

// Bilsøgning og AI-anbefaling. Begge går til Car Service via GraphQL (gennem gatewayen).
// Åben for alle: man skal først logge ind, når man vil booke.
[AllowAnonymous]
public class IndexModel : PageModel
{
    private readonly CarGraphQLClient _cars;

    public IndexModel(CarGraphQLClient cars)
    {
        _cars = cars;
    }

    // Søgefilter (GET, så søgningen kan bogmærkes).
    [BindProperty(SupportsGet = true)] public string? Location { get; set; }
    [BindProperty(SupportsGet = true)] public string? Type { get; set; }
    [BindProperty(SupportsGet = true)] public decimal? MaxPrice { get; set; }
    [BindProperty(SupportsGet = true)] public int? MinPassengers { get; set; }

    // Side i søgeresultatet (?p=2). Car Service sender kun den viste side.
    [BindProperty(SupportsGet = true, Name = "p")] public int PageNumber { get; set; } = 1;
    public const int PageSize = 12;

    // AI-anbefaling (POST).
    [BindProperty] public int Passengers { get; set; } = 4;
    [BindProperty] public decimal RecommendMaxPrice { get; set; } = 800;
    [BindProperty] public string? Wishes { get; set; }

    public PagedList<CarListingDto> Cars { get; private set; } = PagedList<CarListingDto>.Empty(PageSize);
    public CarRecommendationResultDto? Recommendation { get; private set; }
    public string? Error { get; private set; }

    public bool IsFiltered => !string.IsNullOrWhiteSpace(Location) || !string.IsNullOrWhiteSpace(Type)
                              || MaxPrice is not null || MinPassengers is not null;

    public static readonly string[] CarTypes = { "ECONOMY", "COMPACT", "SUV", "LUXURY", "VAN" };

    public async Task OnGetAsync(CancellationToken ct)
    {
        await SearchAsync(ct);
    }

    public async Task<IActionResult> OnPostRecommendAsync(CancellationToken ct)
    {
        try
        {
            Recommendation = await _cars.RecommendAsync(Passengers, RecommendMaxPrice, Wishes, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            Error = "Kunne ikke hente anbefalinger lige nu.";
        }

        await SearchAsync(ct);
        return Page();
    }

    private async Task SearchAsync(CancellationToken ct)
    {
        try
        {
            Cars = await _cars.SearchAsync(Location, Type, MaxPrice, MinPassengers, Math.Max(PageNumber, 1), PageSize, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            Error ??= "Kunne ikke hente biler lige nu.";
        }
    }

    public static string TypeName(string type) => Labels.CarType(type);
}
