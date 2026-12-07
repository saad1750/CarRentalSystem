using CarRental.Shared.Events;

namespace CarRental.BookingService.Services;

// Abstraktion over message broker (RabbitMQ/Kafka). Sendes asynkront, så en
// fejlende Notification Service aldrig kan blokere en bekræftet booking.
public interface IEventPublisher
{
    Task PublishBookingConfirmedAsync(BookingConfirmedEvent bookingConfirmed);

    // Saga-kompensation: Payment Service lytter og refunderer betalingen.
    // Kaster en exception, hvis beskeden ikke kunne sendes, så BookingService kan
    // markere bookingen og prøve igen senere (en refundering må ikke gå tabt).
    Task PublishBookingCancelledAsync(BookingCancelledEvent bookingCancelled);
}
