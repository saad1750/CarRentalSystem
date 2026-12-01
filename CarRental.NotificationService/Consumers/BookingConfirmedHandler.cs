using System.Text.Json;
using CarRental.NotificationService.Services;
using CarRental.Shared.Events;

namespace CarRental.NotificationService.Consumers;

// Selve behandlingen af én "booking.confirmed"-besked.
// Ligger for sig selv, så den kan genbruges af både den kørende consumer
// og KEDA-jobbet, og så den kan testes uden RabbitMQ.
public class BookingConfirmedHandler
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly INotificationService _notificationService;
    private readonly ILogger<BookingConfirmedHandler> _logger;

    public BookingConfirmedHandler(INotificationService notificationService, ILogger<BookingConfirmedHandler> logger)
    {
        _notificationService = notificationService;
        _logger = logger;
    }

    // Kaster ved ugyldig besked (forkert JSON / tom besked). Kalderen nack'er
    // så beskeden, og den havner i dead-letter-køen.
    public async Task HandleAsync(ReadOnlyMemory<byte> body)
    {
        var bookingConfirmed = JsonSerializer.Deserialize<BookingConfirmedEvent>(body.Span, JsonOptions)
                               ?? throw new InvalidOperationException("Empty BookingConfirmedEvent");

        _logger.LogInformation("Received BookingConfirmedEvent for booking {BookingId}", bookingConfirmed.BookingId);

        // Kaster aldrig — retry håndteres inde i NotificationService.
        await _notificationService.NotifyBookingConfirmedAsync(bookingConfirmed);
    }
}