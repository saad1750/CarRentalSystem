using System.Net.Http.Json;

namespace CarRental.Web.Services;

// Taler med Booking Service gennem API Gateway (/api/v1/bookings). Alle kald kræver JWT.
public class BookingApiClient : ApiClientBase
{
    public BookingApiClient(HttpClient http) : base(http)
    {
    }

    // Idempotency-Key: dobbeltklik eller F5 giver den samme booking i stedet for to.
    public Task<ApiResult<BookingInfo>> CreateAsync(int customerId, int carId, DateTime startDate, DateTime endDate,
        string idempotencyKey, CancellationToken ct = default)
    {
        return SendAsync<BookingInfo>(() =>
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/bookings")
            {
                Content = JsonContent.Create(new { customerId, carId, startDate, endDate })
            };
            request.Headers.Add("Idempotency-Key", idempotencyKey);
            return Http.SendAsync(request, ct);
        }, ct);
    }

    public Task<ApiResult<List<BookingInfo>>> GetHistoryAsync(int customerId, CancellationToken ct = default) =>
        SendAsync<List<BookingInfo>>(() => Http.GetAsync($"api/v1/bookings/history/{customerId}", ct), ct);

    public Task<ApiResult<BookingInfo>> CancelAsync(int bookingId, CancellationToken ct = default) =>
        PostActionAsync(bookingId, "cancel", ct);

    // Kun personale (Admin/Employee):
    public Task<ApiResult<BookingInfo>> ConfirmAsync(int bookingId, CancellationToken ct = default) =>
        PostActionAsync(bookingId, "confirm", ct);

    public Task<ApiResult<BookingInfo>> PickupAsync(int bookingId, CancellationToken ct = default) =>
        PostActionAsync(bookingId, "pickup", ct);

    public Task<ApiResult<BookingInfo>> ReturnAsync(int bookingId, CancellationToken ct = default) =>
        PostActionAsync(bookingId, "return", ct);

    private Task<ApiResult<BookingInfo>> PostActionAsync(int bookingId, string action, CancellationToken ct) =>
        SendAsync<BookingInfo>(() => Http.PostAsync($"api/v1/bookings/{bookingId}/{action}", null, ct), ct);
}
