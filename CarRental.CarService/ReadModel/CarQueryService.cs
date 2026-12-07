using CarRental.CarService.Data;
using CarRental.CarService.Models;
using CarRental.Shared.DTOs;
using CarRental.Shared.Enums;
using Microsoft.EntityFrameworkCore;

namespace CarRental.CarService.ReadModel;

public sealed record CarSearchCriteria(
    string? Location = null,
    CarType? Type = null,
    decimal? MaxPricePerDay = null,
    int? MinPassengers = null,
    bool OnlyAvailable = true,
    DateTime? From = null,
    DateTime? To = null,
    string? Sort = null);

// CQRS query-side: læser KUN fra read-modellen og ændrer aldrig noget.
public interface ICarQueryService
{
    // Alle matchende biler. Bruges internt (AI-anbefalinger) og af det forældede GraphQL-felt "cars".
    Task<List<CarListing>> SearchAsync(CarSearchCriteria criteria, CancellationToken ct = default);

    // Én side af søgningen, med det samlede antal. Bruges af REST-søgningen og GraphQL "carsPage".
    Task<PagedResult<CarListing>> SearchPageAsync(CarSearchCriteria criteria, int page, int pageSize, CancellationToken ct = default);
    Task<CarListing?> GetByIdAsync(int carId, CancellationToken ct = default);

    // Admin: biler der er soft-deleted (tombstones). Ligger ikke i read-modellen,
    // så her læses write-modellen med IgnoreQueryFilters.
    Task<List<Car>> GetDeletedAsync(CancellationToken ct = default);
}

public class CarQueryService : ICarQueryService
{
    // Factory i stedet for én DbContext: GraphQL kan køre flere felter parallelt,
    // og en DbContext må ikke bruges af to queries på samme tid.
    private readonly IDbContextFactory<CarDbContext> _dbFactory;

    public CarQueryService(IDbContextFactory<CarDbContext> dbFactory)
    {
        _dbFactory = dbFactory;
    }

    public async Task<List<CarListing>> SearchAsync(CarSearchCriteria criteria, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        return await Filter(db, db.CarListings.AsNoTracking(), criteria)
            .OrderBy(l => l.PricePerDay).ThenBy(l => l.CarId)
            .ToListAsync(ct);
    }

    // Sidevisning i databasen (COUNT + LIMIT/OFFSET), så kun den viste side hentes.
    // Fast sortering (pris, derefter id), så siderne ikke overlapper.
    public async Task<PagedResult<CarListing>> SearchPageAsync(
        CarSearchCriteria criteria, int page, int pageSize, CancellationToken ct = default)
    {
        (page, pageSize) = PagedResult<CarListing>.Normalize(page, pageSize);

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var query = Filter(db, db.CarListings.AsNoTracking(), criteria);

        var total = await query.CountAsync(ct);
        var items = await Order(query, criteria.Sort)
            .Skip(PagedResult<CarListing>.Skip(page, pageSize))
            .Take(pageSize)
            .ToListAsync(ct);

        return new PagedResult<CarListing> { Items = items, Page = page, PageSize = pageSize, TotalCount = total };
    }

    // Sortering sker i databasen før sidevisningen, så side 2 fortsætter hvor side 1 slap.
    // Ukendt eller tom værdi = billigste først. CarId til sidst giver en fast rækkefølge.
    internal static IQueryable<CarListing> Order(IQueryable<CarListing> query, string? sort) => sort switch
    {
        "price-desc" => query.OrderByDescending(l => l.PricePerDay).ThenBy(l => l.CarId),
        "seats" => query.OrderByDescending(l => l.PassengerCapacity).ThenBy(l => l.PricePerDay).ThenBy(l => l.CarId),
        _ => query.OrderBy(l => l.PricePerDay).ThenBy(l => l.CarId)
    };

    private static IQueryable<CarListing> Filter(CarDbContext db, IQueryable<CarListing> query, CarSearchCriteria criteria)
    {
        if (criteria.OnlyAvailable)
            query = query.Where(l => l.IsAvailable);

        if (!string.IsNullOrWhiteSpace(criteria.Location))
        {
            var normalized = criteria.Location.Trim().ToLower();
            query = query.Where(l => l.Location.ToLower() == normalized);
        }

        if (criteria.Type.HasValue)
            query = query.Where(l => l.Type == criteria.Type.Value);

        if (criteria.MaxPricePerDay.HasValue)
            query = query.Where(l => l.PricePerDay <= criteria.MaxPricePerDay.Value);

        if (criteria.MinPassengers.HasValue)
            query = query.Where(l => l.PassengerCapacity >= criteria.MinPassengers.Value);

        // Krav: søg på dato. Biler med en reservation, der overlapper perioden, er ikke ledige.
        // Uden periode vises alle biler i drift (de kan stadig være booket på andre datoer).
        if (criteria.From is { } fromDate && criteria.To is { } toDate && toDate > fromDate)
        {
            var from = Services.CarService.ToUtc(fromDate);
            var to = Services.CarService.ToUtc(toDate);
            query = query.Where(l => !db.CarReservations.Any(r => r.CarId == l.CarId && r.StartDate < to && r.EndDate > from));
        }

        return query;
    }

    public async Task<CarListing?> GetByIdAsync(int carId, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        return await db.CarListings.AsNoTracking().FirstOrDefaultAsync(l => l.CarId == carId, ct);
    }

    public async Task<List<Car>> GetDeletedAsync(CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        return await db.Cars.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.IsDeleted)
            .OrderByDescending(c => c.DeletedAt)
            .ToListAsync(ct);
    }
}
