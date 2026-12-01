using CarRental.NotificationService.Messaging;
using CarRental.Shared.Messaging;
using Microsoft.Extensions.Options;

namespace CarRental.NotificationService.Consumers;

// Kørende consumer (bruges i docker compose / lokal udvikling).
// Lytter på "booking.confirmed" fra Booking Service og sender bekræftelse
// via email/SMS. Er Notification Service nede, venter beskederne i køen og
// behandles når servicen kommer op igen — bookingen påvirkes aldrig.
// I Kubernetes køres servicen i stedet som KEDA ScaledJob (se Jobs/NotificationJob.cs).
public class BookingConfirmedConsumer : RabbitMqConsumer
{
    private readonly BookingConfirmedHandler _handler;

    public BookingConfirmedConsumer(
        BookingConfirmedHandler handler,
        IOptions<RabbitMqOptions> options,
        ILogger<BookingConfirmedConsumer> logger)
        : base(options, logger)
    {
        _handler = handler;
    }

    protected override string QueueName => NotificationTopology.BookingConfirmedQueue;

    protected override IReadOnlyCollection<string> RoutingKeys => [MessagingTopology.RoutingKeys.BookingConfirmed];

    protected override Task HandleMessageAsync(string routingKey, ReadOnlyMemory<byte> body, CancellationToken cancellationToken)
        => _handler.HandleAsync(body);
}