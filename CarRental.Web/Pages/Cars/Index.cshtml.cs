using System.Globalization;
using CarRental.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Routing;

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

    // Sortering af resultaterne: "price-asc", "price-desc" eller "seats". Tom = Car Service' rækkefølge.
    [BindProperty(SupportsGet = true)] public string? Sort { get; set; }

    public static readonly (string Value, string Label)[] SortOptions =
    {
        ("", "Anbefalet"),
        ("price-asc", "Pris: lav til høj"),
        ("price-desc", "Pris: høj til lav"),
        ("seats", "Flest pladser")
    };

    // AI-anbefaling (POST).
    [BindProperty] public int Passengers { get; set; } = 4;
    [BindProperty] public decimal RecommendMaxPrice { get; set; } = 800;
    [BindProperty] public string? Wishes { get; set; }

    public List<CarListingDto> Cars { get; private set; } = new();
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
            var cars = await _cars.SearchAsync(Location, Type, MaxPrice, MinPassengers, ct);
            Cars = Sort switch
            {
                "price-asc" => cars.OrderBy(c => c.PricePerDay).ToList(),
                "price-desc" => cars.OrderByDescending(c => c.PricePerDay).ToList(),
                "seats" => cars.OrderByDescending(c => c.PassengerCapacity).ThenBy(c => c.PricePerDay).ToList(),
                _ => cars
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            Error ??= "Kunne ikke hente biler lige nu.";
        }
    }

    public static string TypeName(string type) => Labels.CarType(type);

    // De valgte filtre som "chips" over resultaterne. Hver chip har et link, der fjerner netop det filter.
    public List<(string Label, string RemoveUrl)> ActiveFilters()
    {
        var current = new Dictionary<string, string?>
        {
            ["Location"] = Location,
            ["Type"] = Type,
            ["MaxPrice"] = MaxPrice?.ToString(CultureInfo.InvariantCulture),
            ["MinPassengers"] = MinPassengers?.ToString(CultureInfo.InvariantCulture),
            ["Sort"] = Sort
        };

        string Without(string key) => Url.Page("/Cars/Index", new RouteValueDictionary(current
            .Where(kv => kv.Key != key && !string.IsNullOrEmpty(kv.Value))
            .ToDictionary(kv => kv.Key, kv => (object?)kv.Value))) ?? "/Cars";

        var chips = new List<(string, string)>();
        if (!string.IsNullOrWhiteSpace(Location)) chips.Add(($"Afhentning: {Location}", Without("Location")));
        if (!string.IsNullOrWhiteSpace(Type)) chips.Add(($"Type: {Labels.CarType(Type)}", Without("Type")));
        if (MaxPrice is not null) chips.Add(($"Op til {Labels.Kr(MaxPrice.Value)}", Without("MaxPrice")));
        if (MinPassengers is not null) chips.Add(($"Mindst {MinPassengers} pladser", Without("MinPassengers")));
        return chips;
    }
}
