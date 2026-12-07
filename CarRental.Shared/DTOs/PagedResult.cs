namespace CarRental.Shared.DTOs;

// Én side af et resultat. Bruges af REST-endpoints, der ellers ville returnere alt på én gang
// (bilsøgning, bookinghistorik). REST sender Items i body og resten som headers
// (X-Total-Count, X-Page, X-Page-Size, X-Total-Pages), så v1-kontrakten (et JSON-array) bevares.
public sealed class PagedResult<T>
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public IReadOnlyList<T> Items { get; init; } = Array.Empty<T>();
    public int Page { get; init; }
    public int PageSize { get; init; }
    public int TotalCount { get; init; }

    public int TotalPages => TotalCount == 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
    public bool HasPreviousPage => Page > 1;
    public bool HasNextPage => Page < TotalPages;

    // Side under 1 bliver 1; sidestørrelse holdes mellem 1 og MaxPageSize.
    public static (int Page, int PageSize) Normalize(int? page, int? pageSize, int defaultPageSize = DefaultPageSize) =>
        (Math.Max(page ?? 1, 1), Math.Clamp(pageSize ?? defaultPageSize, 1, MaxPageSize));

    public static int Skip(int page, int pageSize) => (page - 1) * pageSize;
}
