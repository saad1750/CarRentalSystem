using CarRental.Shared.Messaging;
using RabbitMQ.Client;

namespace CarRental.NotificationService.Messaging;

// Opretter exchanges, dead-letter-kø og Notification Service's egen kø.
// Bruges både af den kørende consumer (docker compose) og af KEDA-jobbet,
// så de to måder at køre servicen på altid bruger præcis samme topologi.
// Alle kald er idempotente: findes tingene allerede, sker der ingenting.
public static class NotificationTopology
{
    public const string BookingConfirmedQueue = "notification-service.booking-confirmed";

    public static async Task DeclareAsync(
        IChannel channel,
        string queueName,
        IEnumerable<string> routingKeys,
        CancellationToken cancellationToken = default)
    {
        // Exchange for events + dead-letter-opsætning.
        await channel.ExchangeDeclareAsync(MessagingTopology.EventsExchange, ExchangeType.Topic,
            durable: true, autoDelete: false, cancellationToken: cancellationToken);
        await channel.ExchangeDeclareAsync(MessagingTopology.DeadLetterExchange, ExchangeType.Fanout,
            durable: true, autoDelete: false, cancellationToken: cancellationToken);
        await channel.QueueDeclareAsync(MessagingTopology.DeadLetterQueue,
            durable: true, exclusive: false, autoDelete: false, cancellationToken: cancellationToken);
        await channel.QueueBindAsync(MessagingTopology.DeadLetterQueue, MessagingTopology.DeadLetterExchange,
            routingKey: string.Empty, cancellationToken: cancellationToken);

        // Servicens egen kø, bundet til de events den vil have.
        // Durable: beskeder venter i køen, også når ingen job/consumer kører.
        await channel.QueueDeclareAsync(queueName, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?> { ["x-dead-letter-exchange"] = MessagingTopology.DeadLetterExchange },
            cancellationToken: cancellationToken);

        foreach (var routingKey in routingKeys)
            await channel.QueueBindAsync(queueName, MessagingTopology.EventsExchange, routingKey,
                cancellationToken: cancellationToken);
    }
}