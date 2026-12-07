using CarRental.BookingService.Models;

namespace CarRental.BookingService.Services;

// CQRS: kommandosiden af Booking Service. Alt der ændrer bookinger, inkl. sagaen
// og håndtering af betalings-events. Forespørgsler ligger i Queries/IBookingQueries.
public interface IBookingService
{
    // Krav: booking af bil for en valgt periode.
    // Med en idempotencyKey giver samme request flere gange kun én booking.
    Task<BookingResult> CreateBookingAsync(int customerId, int carId, DateTime startDate, DateTime endDate,
        string? idempotencyKey = null);

    // Krav: annullering af booking.
    // requestedByCustomerId: kundens id, når en kunde annullerer (må kun annullere sine egne).
    // null = personale (Admin/Employee), som må annullere alle.
    Task<BookingResult> CancelBookingAsync(int bookingId, int? requestedByCustomerId = null);

    // Krav: tjek om booking allerede findes.
    Task<bool> HasOverlappingBookingAsync(int customerId, int carId, DateTime startDate, DateTime endDate);

    // Kaldes når Payment Service melder gennemført betaling (payment.succeeded).
    // Commutative: giver samme slutresultat uanset rækkefølgen af betalings-events.
    Task<BookingResult> ConfirmBookingAsync(int bookingId, int? paymentId = null);

    // Kaldes hvis Payment Service melder fejlet betaling (saga-kompensation).
    // Commutative: ignoreres, hvis betalingen allerede er modtaget.
    Task HandlePaymentFailedAsync(int bookingId, string? reason = null, int? paymentId = null);

    // Saga: opgiver ventende bookinger, hvis betalingsfrist er overskredet. Returnerer antal.
    Task<int> ExpireOverdueBookingsAsync(DateTime now);

    // Saga: prøver igen at frigive biler, hvor Car Service ikke svarede. Returnerer antal frigivet.
    Task<int> RetryCarReleasesAsync();

    // Saga: sender booking.cancelled igen, hvor RabbitMQ ikke kunne nås. Returnerer antal sendt.
    Task<int> RetryCancellationEventsAsync();

    // Personale-funktioner.
    Task<BookingResult> ConfirmPickupAsync(int bookingId);
    Task<BookingResult> RegisterReturnAsync(int bookingId);
}

// Generisk resultat fra alle BookingService-metoder.
// IsReplay: bookingen fandtes allerede for denne Idempotency-Key og er bare sendt igen.
// IsConflict: Idempotency-Key er allerede brugt til en anden request.
// IsForbidden: brugeren må ikke ændre denne booking (fx en anden kundes) – giver 403.
public record BookingResult(bool Success, string? Error, Booking? Booking, bool IsReplay = false, bool IsConflict = false,
    bool IsForbidden = false);
