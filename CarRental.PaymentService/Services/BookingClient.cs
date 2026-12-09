using System.Net;
using System.Net.Http.Json;

namespace CarRental.PaymentService.Services;

// Resultatet af tjekket mod Booking Service, før der trækkes penge.
public enum BookingCheck
{
    Ok,            // bookingen er kundens egen, og beløbet er bookingens pris
    NotFound,      // bookingen findes ikke blandt kundens bookinger
    WrongAmount,   // beløbet passer ikke med bookingens pris
    Unavailable    // Booking Service svarer ikke
}

// Payment Service stoler ikke på det beløb, klienten sender. Før betalingen spørges
// Booking Service (REST), om bookingen tilhører kunden, og hvad den koster.
public interface IBookingClient
{
    Task<BookingCheck> CheckAsync(int bookingId, decimal amount, string customerId, string? authorization,
        CancellationToken ct = default);

    // Kun ejerskab: tilhører bookingen kunden? Bruges, når en kunde slår en betaling op.
    // Svarer Ok, NotFound eller Unavailable (aldrig WrongAmount).
    Task<BookingCheck> CheckOwnerAsync(int bookingId, string customerId, string? authorization,
        CancellationToken ct = default);
}

public class BookingClient : IBookingClient
{
    private readonly HttpClient _http;
    private readonly ILogger<BookingClient> _logger;

    public BookingClient(HttpClient http, ILogger<BookingClient> logger)
    {
        _http = http;
        _logger = logger;
    }

    // Kun de felter, vi har brug for, fra Booking Service' svar.
    private sealed record BookingDto(int Id, int CustomerId, decimal TotalPrice);

    public async Task<BookingCheck> CheckAsync(int bookingId, decimal amount, string customerId,
        string? authorization, CancellationToken ct = default)
    {
        var (check, booking) = await FetchOwnBookingAsync(bookingId, customerId, authorization, ct);
        if (check != BookingCheck.Ok)
            return check;

        return booking!.TotalPrice == amount ? BookingCheck.Ok : BookingCheck.WrongAmount;
    }

    public async Task<BookingCheck> CheckOwnerAsync(int bookingId, string customerId,
        string? authorization, CancellationToken ct = default)
    {
        var (check, _) = await FetchOwnBookingAsync(bookingId, customerId, authorization, ct);
        return check;
    }

    // Henter bookingen hos Booking Service og tjekker, at den er kundens egen.
    private async Task<(BookingCheck Check, BookingDto? Booking)> FetchOwnBookingAsync(int bookingId,
        string customerId, string? authorization, CancellationToken ct)
    {
        // Selve bookingen. Kundens token sendes med, så Booking Service selv
        // tjekker, at man kun kan se sine egne bookinger (403 ellers).
        using var request = new HttpRequestMessage(HttpMethod.Get, $"api/v1/bookings/{bookingId}");
        if (!string.IsNullOrEmpty(authorization))
            request.Headers.TryAddWithoutValidation("Authorization", authorization);

        try
        {
            using var response = await _http.SendAsync(request, ct);
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
                return (BookingCheck.NotFound, null);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Booking Service answered {Status} for booking {BookingId}",
                    (int)response.StatusCode, bookingId);
                return (BookingCheck.Unavailable, null);
            }

            var booking = await response.Content.ReadFromJsonAsync<BookingDto>(cancellationToken: ct);
            if (booking is null || booking.CustomerId.ToString() != customerId)
                return (BookingCheck.NotFound, null);

            return (BookingCheck.Ok, booking);
        }
        catch (Exception ex) when ((ex is HttpRequestException || ex is TaskCanceledException) && !ct.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Could not reach Booking Service for booking {BookingId}", bookingId);
            return (BookingCheck.Unavailable, null);
        }
    }
}
