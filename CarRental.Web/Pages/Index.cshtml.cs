using CarRental.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CarRental.Web.Pages;

// Forsiden. Bilerne i karrusellen hentes fra Car Service via GraphQL (samme data som søgningen),
// så karrusellen altid viser de biler, der faktisk er i databasen.
[AllowAnonymous]
public class IndexModel : PageModel
{
    private const int CarouselSize = 10;

    private readonly CarGraphQLClient _cars;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<IndexModel> _logger;

    public IndexModel(CarGraphQLClient cars, IWebHostEnvironment env, ILogger<IndexModel> logger)
    {
        _cars = cars;
        _env = env;
        _logger = logger;
    }

    public List<CarListingDto> Cars { get; private set; } = new();

    public async Task OnGetAsync(CancellationToken ct)
    {
        try
        {
            // Én bil pr. model. Biltyperne blandes (economy, SUV, luksus, ...), og biler med
            // eget foto i wwwroot/img/cars/photos vises først inden for hver type.
            // pageSize 100 er maks. pr. side i Car Service – nok til hele flåden på forsiden.
            var cars = (await _cars.SearchAsync(null, null, null, null, page: 1, pageSize: 100, ct: ct)).Items;
            var perType = cars
                .GroupBy(c => c.DisplayName)
                .Select(g => g.OrderBy(c => c.PricePerDay).First())
                .GroupBy(c => c.Type)
                .Select(g => new Queue<CarListingDto>(g
                    .OrderByDescending(c => HasOwnPhoto(c))
                    .ThenBy(c => c.PricePerDay)))
                .ToList();

            // Skiftevis én bil fra hver type, indtil karrusellen er fuld.
            while (Cars.Count < CarouselSize && perType.Any(q => q.Count > 0))
                foreach (var queue in perType.Where(q => q.Count > 0))
                    if (Cars.Count < CarouselSize)
                        Cars.Add(queue.Dequeue());
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException)
        {
            // Forsiden skal virke, selvom Car Service er nede. Karrusellen skjules så bare.
            _logger.LogWarning(ex, "Could not load cars for the front page carousel");
        }
    }

    private bool HasOwnPhoto(CarListingDto car) =>
        _env.WebRootFileProvider.GetFileInfo(Labels.CarPhoto(car.DisplayName)).Exists;
}
