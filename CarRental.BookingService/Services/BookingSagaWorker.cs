using Microsoft.Extensions.Options;

namespace CarRental.BookingService.Services;

// Baggrundsjob for booking-sagaen. Kører hvert CheckIntervalSeconds og:
//   1. opgiver bookinger, der ikke er betalt inden for PaymentTimeoutMinutes
//      (kompensation: status Failed og bilen frigives), og
//   2. prøver igen at frigive biler, hvor et tidligere kald til Car Service fejlede.
//   3. sender booking.cancelled igen, hvor RabbitMQ var nede (så en refundering aldrig går tabt).
// Så ender en booking aldrig med at holde en bil fast, selv hvis Payment Service
// aldrig svarer eller Car Service var nede under kompensationen.
public class BookingSagaWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<BookingSagaWorker> _logger;
    private readonly TimeSpan _interval;

    public BookingSagaWorker(IServiceScopeFactory scopeFactory, IOptions<SagaOptions> options, ILogger<BookingSagaWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _interval = TimeSpan.FromSeconds(options.Value.CheckIntervalSeconds);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_interval);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                // IBookingService er scoped, så der laves et nyt scope pr. runde.
                using var scope = _scopeFactory.CreateScope();
                var bookings = scope.ServiceProvider.GetRequiredService<IBookingService>();

                var expired = await bookings.ExpireOverdueBookingsAsync(DateTime.UtcNow);
                var released = await bookings.RetryCarReleasesAsync();
                var cancellations = await bookings.RetryCancellationEventsAsync();

                if (expired > 0 || released > 0 || cancellations > 0)
                    _logger.LogInformation(
                        "Saga: {Expired} unpaid booking(s) expired, {Released} car release(s) retried, {Cancellations} booking.cancelled event(s) sent",
                        expired, released, cancellations);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Fx databasen er nede. Næste runde prøver igen.
                _logger.LogWarning(ex, "Saga check failed, will retry");
            }
        }
    }
}
