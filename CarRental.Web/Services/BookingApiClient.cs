using System.Net;
using System.Net.Http.Json;

namespace CarRental.Web.Services;

// Samme værdier som CarRental.Shared.Enums.BookingStatus (JSON sendes som tal).
public enum BookingStatus
{
    Pending = 0,
    Confirmed = 1,
    CancelledFree = 2,
    CancelledWithFee = 3,
    PickedUp = 4,
    Completed = 5,
    Failed = 6
}

// De sidste felter (CarType, RefundRequired, DurationInDays) bruges til billeder og personale-siden.
public record BookingInfo(
    int Id,
    int CarId,
    DateTime StartDate,
    DateTime EndDate,
    decimal TotalPrice,
    string? CarMake,
    string? CarModel,
    string? PickupLocation,
    BookingStatus Status,
    decimal? CancellationFee,
    string? FailureReason,
    CarType CarType = CarType.Economy,
    bool RefundRequired = false,
    int DurationInDays = 0,
    int CustomerId = 0);

public record BookingCallResult(BookingInfo? Booking, string? Error);

// Én side af personalets booking-oversigt (GET /api/v1/bookings). TotalCount kommer fra X-Total-Count.
public record BookingPage(List<BookingInfo> Items, int TotalCount, int Page, int PageSize)
{
    public int TotalPages => PageSize <= 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
}

// Taler med Booking Service gennem API Gateway (REST, versioneret: /api/v1/bookings).
// BearerTokenHandler sætter automatisk brugerens JWT på hvert kald (se Program.cs).
public class BookingApiClient
{
    private readonly HttpClient _http;

    public BookingApiClient(HttpClient http)
    {
        _http = http;
    }

    // Idempotency-Key: samme nøgle (fx dobbeltklik på "Book") giver samme booking tilbage.
    public async Task<BookingCallResult> CreateAsync(int customerId, int carId, DateTime start, DateTime end,
        string idempotencyKey, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/bookings")
        {
            Content = JsonContent.Create(new
            {
                customerId,
                carId,
                startDate = DateTime.SpecifyKind(start, DateTimeKind.Utc),
                endDate = DateTime.SpecifyKind(end, DateTimeKind.Utc)
            })
        };
        request.Headers.Add("Idempotency-Key", idempotencyKey);

        using var response = await _http.SendAsync(request, ct);
        return await ReadAsync(response, ct);
    }

    public Task<BookingCallResult> CancelAsync(int bookingId, CancellationToken ct = default) =>
        PostActionAsync(bookingId, "cancel", ct);

    // Kun personale (Admin/Employee):
    public Task<BookingCallResult> ConfirmAsync(int bookingId, CancellationToken ct = default) =>
        PostActionAsync(bookingId, "confirm", ct);

    public Task<BookingCallResult> PickupAsync(int bookingId, CancellationToken ct = default) =>
        PostActionAsync(bookingId, "pickup", ct);

    public Task<BookingCallResult> ReturnAsync(int bookingId, CancellationToken ct = default) =>
        PostActionAsync(bookingId, "return", ct);

    // Kun personale: alle bookinger i en visning (pickups/returns/active/overdue/all), side for side.
    public async Task<BookingPage> SearchAsync(string view, string? search, IEnumerable<int> customerIds,
        int page, int pageSize, CancellationToken ct = default)
    {
        var query = new List<string> { $"view={Uri.EscapeDataString(view)}", $"page={page}", $"pageSize={pageSize}" };
        if (!string.IsNullOrWhiteSpace(search))
            query.Add($"search={Uri.EscapeDataString(search.Trim())}");
        query.AddRange(customerIds.Select(id => $"customerIds={id}"));

        using var response = await _http.GetAsync($"api/v1/bookings?{string.Join('&', query)}", ct);
        response.EnsureSuccessStatusCode();

        var items = await response.Content.ReadFromJsonAsync<List<BookingInfo>>(cancellationToken: ct) ?? new();
        var total = response.Headers.TryGetValues("X-Total-Count", out var values) && int.TryParse(values.FirstOrDefault(), out var t)
            ? t : items.Count;
        return new BookingPage(items, total, page, pageSize);
    }

    // Kun personale: antal bookinger pr. visning (til fanerne).
    public async Task<Dictionary<string, int>> GetSummaryAsync(CancellationToken ct = default) =>
        await _http.GetFromJsonAsync<Dictionary<string, int>>("api/v1/bookings/summary", ct) ?? new();

    // Én side af historikken, nyeste først. Antal og sider kommer som headers fra Booking Service.
    public async Task<PagedList<BookingInfo>> GetHistoryAsync(int customerId, int page, int pageSize,
        CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(
            $"api/v1/bookings/history/{customerId}?page={page}&pageSize={pageSize}", ct);
        response.EnsureSuccessStatusCode();

        var items = await response.Content.ReadFromJsonAsync<List<BookingInfo>>(cancellationToken: ct) ?? new();
        return new PagedList<BookingInfo>(
            items,
            Header(response, "X-Page") ?? page,
            Header(response, "X-Page-Size") ?? pageSize,
            Header(response, "X-Total-Count") ?? items.Count,
            Header(response, "X-Total-Pages") ?? (items.Count > 0 ? 1 : 0));
    }

    private static int? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) && int.TryParse(values.FirstOrDefault(), out var value)
            ? value
            : null;

    private async Task<BookingCallResult> PostActionAsync(int bookingId, string action, CancellationToken ct)
    {
        using var response = await _http.PostAsync($"api/v1/bookings/{bookingId}/{action}", content: null, ct);
        return await ReadAsync(response, ct);
    }

    private static async Task<BookingCallResult> ReadAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
            return new BookingCallResult(await response.Content.ReadFromJsonAsync<BookingInfo>(cancellationToken: ct), null);

        var text = await response.Content.ReadAsStringAsync(ct);
        return new BookingCallResult(null, response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => "Du skal logge ind igen.",
            HttpStatusCode.Forbidden => "Du har ikke adgang til denne booking.",
            _ => string.IsNullOrWhiteSpace(text) ? $"Fejl ({(int)response.StatusCode})." : Translate(text.Trim('"'))
        });
    }

    // De almindeligste beskeder fra Booking Service på dansk. Ukendte vises som de er.
    private static string Translate(string message) => message switch
    {
        "Car is not available for the selected period." => "Bilen er ikke ledig i den valgte periode. Vælg andre datoer eller en anden bil.",
        "Car was just booked by another customer for this period." => "En anden kunde har lige booket bilen i den periode. Vælg andre datoer eller en anden bil.",
        "An overlapping booking already exists for this car." => "Bilen er allerede booket i en del af perioden.",
        "End date must be after start date." => "Afleveringsdatoen skal være efter afhentningsdatoen.",
        "Customer is under 21 years old" => "Du skal være mindst 21 år for at leje en bil.",
        "Customer does not have a valid driver's licence" => "Du skal have et gyldigt kørekort for at leje en bil. Tjek din profil.",
        "Pickup and return are not possible on Sundays (closed)." => "Vi har lukket om søndagen, så bilen kan ikke hentes eller afleveres den dag.",
        "Driver's licence expires before the rental period ends" => "Dit kørekort udløber, før bilen skal afleveres. Det skal gælde hele lejeperioden. Tjek din profil.",
        _ => message
    };
}
