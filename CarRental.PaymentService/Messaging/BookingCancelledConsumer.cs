using System.Text.Json;
using CarRental.PaymentService.Services;
using CarRental.Shared.Events;
using CarRental.Shared.Messaging;
using Microsoft.Extensions.Options;

namespace CarRental.PaymentService.Messaging;

// Saga-kompensation: booking.cancelled -> refunder betalingen.
public class BookingCancelledConsumer : RabbitMqConsumer
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IServiceScopeFactory _scopeFactory;

    public BookingCancelledConsumer(
        IServiceScopeFactory scopeFactory,
        IOptions<RabbitMqOptions> options,
        ILogger<BookingCancelledConsumer> logger)
        : base(options, logger)
    {
        _scopeFactory = scopeFactory;
    }

    protected override string QueueName => "payment-service.booking-events";

    protected override IReadOnlyCollection<string> RoutingKeys => [MessagingTopology.RoutingKeys.BookingCancelled];

    protected override async Task HandleMessageAsync(string routingKey, ReadOnlyMemory<byte> body, CancellationToken cancellationToken)
    {
        var evt = JsonSerializer.Deserialize<BookingCancelledEvent>(body.Span, JsonOptions)
                  ?? throw new InvalidOperationException("Empty BookingCancelledEvent");

        // IPaymentService er scoped (DbContext), så der laves et scope pr. besked.
        using var scope = _scopeFactory.CreateScope();
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();

        await payments.HandleBookingCancelledAsync(evt.BookingId, evt.RefundAmount);
        Logger.LogInformation("Handled cancellation of booking {BookingId}, refund {Amount}", evt.BookingId, evt.RefundAmount);
    }
}