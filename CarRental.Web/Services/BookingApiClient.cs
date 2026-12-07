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
    int DurationInDays = 0);

public record BookingCallResult(BookingInfo? Booking, string? Error);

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
            _ => string.IsNullOrWhiteSpace(text) ? $"Fejl ({(int)response.StatusCode})." : text.Trim('"')
        });
    }
}
