using CarRental.CarService.ReadModel;
using CarRental.Shared.DTOs;

namespace CarRental.CarService.GraphQL;

// GraphQL-typen for én side af bilsøgningen (feltet "carsPage").
// En konkret klasse i stedet for PagedResult<T>, så typen får et pænt navn i skemaet.
public class CarPage
{
    public const int DefaultPageSize = 12;

    public IReadOnlyList<CarListing> Items { get; init; } = Array.Empty<CarListing>();
    public int Page { get; init; }
    public int PageSize { get; init; }
    public int TotalCount { get; init; }
    public int TotalPages { get; init; }
    public bool HasNextPage { get; init; }
    public bool HasPreviousPage { get; init; }

    public static CarPage From(PagedResult<CarListing> result) => new()
    {
        Items = result.Items,
        Page = result.Page,
        PageSize = result.PageSize,
        TotalCount = result.TotalCount,
        TotalPages = result.TotalPages,
        HasNextPage = result.HasNextPage,
        HasPreviousPage = result.HasPreviousPage
    };
}
