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

    // Krav: søg på dato. Kun datoen bruges; afhentning og aflevering er kl. 10 (samme som booking-siden).
    [BindProperty(SupportsGet = true)] public DateTime? From { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? To { get; set; }

    // Datoerne er gyldige og bruges i søgningen (og sendes videre til booking-siden).
    public bool HasPeriod => From is not null && To is not null && To > From;
    public string? DateError { get; private set; }

    // Sortering af resultaterne: "price-asc", "price-desc" eller "seats". Tom = billigste først.
    [BindProperty(SupportsGet = true)] public string? Sort { get; set; }

    public static readonly (string Value, string Label)[] SortOptions =
    {
        ("", "Anbefalet"),
        ("price-asc", "Pris: lav til høj"),
        ("price-desc", "Pris: høj til lav"),
        ("seats", "Flest pladser")
    };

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
                              || MaxPrice is not null || MinPassengers is not null || From is not null;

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
            CheckDates();
            // Sorteringen sker i Car Service før sidevisningen, så den gælder hele resultatet.
            Cars = await _cars.SearchAsync(Location, Type, MaxPrice, MinPassengers, Math.Max(PageNumber, 1), PageSize,
                HasPeriod ? AtTen(From!.Value) : null, HasPeriod ? AtTen(To!.Value) : null, Sort, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            Error ??= "Kunne ikke hente biler lige nu.";
        }
    }

    public static string TypeName(string type) => Labels.CarType(type);

    // Kun afhentning valgt: lej én dag. Forkerte datoer: søg uden datoer og vis en besked.
    private void CheckDates()
    {
        if (From is null && To is null)
            return;

        if (From is not null && To is null)
            To = SiteInfo.NextOpenDay(From.Value.Date.AddDays(1));

        if (From is null || To <= From)
        {
            DateError = "Afleveringsdatoen skal være efter afhentningsdatoen.";
            From = To = null;
        }
        else if (From.Value.Date < DateTime.Today)
        {
            DateError = "Afhentningsdatoen kan ikke ligge i fortiden.";
            From = To = null;
        }
        else if (SiteInfo.IsClosed(From.Value) || SiteInfo.IsClosed(To!.Value))
        {
            DateError = SiteInfo.ClosedDayMessage + " Vælg en anden dato.";
            From = To = null;
        }
    }

    // Afhentning og aflevering kl. 10 lokal tid, sendt som UTC (samme regel som Bookings/Create).
    private static DateTime AtTen(DateTime date) => date.Date.AddHours(10).ToUniversalTime();

    public string PeriodLabel => HasPeriod
        ? $"{From!.Value:dd-MM} – {To!.Value:dd-MM-yyyy} ({(To.Value.Date - From.Value.Date).Days} dage)"
        : "";

    // De valgte filtre som "chips" over resultaterne. Hver chip har et link, der fjerner netop det filter.
    public List<(string Label, string RemoveUrl)> ActiveFilters()
    {
        var current = new Dictionary<string, string?>
        {
            ["Location"] = Location,
            ["Type"] = Type,
            ["MaxPrice"] = MaxPrice?.ToString(CultureInfo.InvariantCulture),
            ["MinPassengers"] = MinPassengers?.ToString(CultureInfo.InvariantCulture),
            ["From"] = From?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["To"] = To?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["Sort"] = Sort
        };

        string Without(string key) => Url.Page("/Cars/Index", new RouteValueDictionary(current
            .Where(kv => kv.Key != key && !string.IsNullOrEmpty(kv.Value))
            .ToDictionary(kv => kv.Key, kv => (object?)kv.Value))) ?? "/Cars";

        var chips = new List<(string, string)>();
        if (HasPeriod)
        {
            // Datoerne hører sammen, så chippen fjerner begge.
            var withoutDates = Url.Page("/Cars/Index", new RouteValueDictionary(current
                .Where(kv => kv.Key is not ("From" or "To") && !string.IsNullOrEmpty(kv.Value))
                .ToDictionary(kv => kv.Key, kv => (object?)kv.Value))) ?? "/Cars";
            chips.Add(($"Ledig {PeriodLabel}", withoutDates));
        }
        if (!string.IsNullOrWhiteSpace(Location)) chips.Add(($"Afhentning: {Location}", Without("Location")));
        if (!string.IsNullOrWhiteSpace(Type)) chips.Add(($"Type: {Labels.CarType(Type)}", Without("Type")));
        if (MaxPrice is not null) chips.Add(($"Op til {Labels.Kr(MaxPrice.Value)}", Without("MaxPrice")));
        if (MinPassengers is not null) chips.Add(($"Mindst {MinPassengers} pladser", Without("MinPassengers")));
        return chips;
    }
}
