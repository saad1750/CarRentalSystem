using System.Net;
using System.Net.Http.Json;

namespace CarRental.Web.Services;

// Samme værdier som CarRental.Shared.Enums.PaymentStatus (JSON sendes som tal).
public enum PaymentStatus
{
    Pending = 0,
    Succeeded = 1,
    Failed = 2,
    Refunded = 3
}

// Svar fra Payment Service (POST /api/v1/payments og GET /api/v1/payments/booking/{id}).
public record PaymentInfo(
    int Id,
    int BookingId,
    decimal Amount,
    PaymentStatus Status,
    DateTime CreatedAt,
    DateTime? ProcessedAt,
    string? FailureReason,
    decimal? RefundedAmount,
    DateTime? RefundedAt);

// Resultat af et kald: enten en betaling, eller en fejl der kan vises til brugeren.
public record PaymentCallResult(PaymentInfo? Payment, string? Error)
{
    public static PaymentCallResult Ok(PaymentInfo payment) => new(payment, null);
    public static PaymentCallResult Fail(string error) => new(null, error);
}

// Taler med Payment Service gennem API Gateway (REST, versioneret: /api/v1/payments).
// BearerTokenHandler sætter automatisk brugerens JWT på hvert kald (se Program.cs).
public class PaymentApiClient
{
    private readonly HttpClient _http;

    public PaymentApiClient(HttpClient http)
    {
        _http = http;
    }

    // Idempotency-Key: samme nøgle sendt igen (dobbeltklik, F5, retry) giver den samme
    // betaling tilbage i stedet for at trække pengene to gange.
    public async Task<PaymentCallResult> PayAsync(int bookingId, decimal amount, string idempotencyKey,
        CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/payments")
        {
            Content = JsonContent.Create(new { bookingId, amount })
        };
        request.Headers.Add("Idempotency-Key", idempotencyKey);

        using var response = await _http.SendAsync(request, ct);
        return await ReadAsync(response, ct);
    }

    public async Task<PaymentCallResult> GetByBookingAsync(int bookingId, CancellationToken ct = default)
    {
        using var response = await _http.GetAsync($"api/v1/payments/booking/{bookingId}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return PaymentCallResult.Fail($"Der findes ingen betaling for booking {bookingId}.");

        return await ReadAsync(response, ct);
    }

    // Kun personale: seneste betaling for en side bookinger på én gang (til overblikket).
    public async Task<Dictionary<int, PaymentInfo>> GetByBookingsAsync(IEnumerable<int> bookingIds, CancellationToken ct = default)
    {
        var ids = bookingIds.Distinct().ToList();
        if (ids.Count == 0)
            return new();

        var query = string.Join('&', ids.Select(id => $"bookingId={id}"));
        var payments = await _http.GetFromJsonAsync<List<PaymentInfo>>($"api/v1/payments?{query}", ct) ?? new();
        return payments.ToDictionary(p => p.BookingId);
    }

    private static async Task<PaymentCallResult> ReadAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
        {
            var payment = await response.Content.ReadFromJsonAsync<PaymentInfo>(cancellationToken: ct);
            return payment is null ? PaymentCallResult.Fail("Tomt svar fra Payment Service.") : PaymentCallResult.Ok(payment);
        }

        return PaymentCallResult.Fail(response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => "Du skal logge ind igen for at betale.",
            HttpStatusCode.Forbidden => "Du har ikke adgang til at betale.",
            HttpStatusCode.BadRequest => "Beløbet passer ikke med bookingens pris.",
            HttpStatusCode.NotFound => "Bookingen blev ikke fundet blandt dine bookinger.",
            HttpStatusCode.ServiceUnavailable => "Bookingen kunne ikke kontrolleres lige nu. Prøv igen om lidt.",
            _ => $"Betalingen kunne ikke gennemføres lige nu ({(int)response.StatusCode}). Prøv igen."
        });
    }
}
