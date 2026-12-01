using CarRental.NotificationService.Consumers;
using CarRental.NotificationService.Messaging;
using CarRental.Shared.Messaging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace CarRental.NotificationService.Jobs;

public class NotificationJobOptions
{
    public const string SectionName = "NotificationJob";

    // Højst så mange beskeder pr. kørsel. Er der flere, starter KEDA bare et nyt job.
    public int MaxMessagesPerRun { get; set; } = 100;
}

public record NotificationJobResult(int Processed, int Failed);

// Serverless-udgaven af Notification Service (KEDA ScaledJob).
// KEDA holder øje med længden af køen og starter en pod, når der ligger beskeder.
// Jobbet tømmer køen (op til MaxMessagesPerRun), og afslutter så — der kører
// altså ingen pod, når der ikke er noget at lave (scale-to-zero).
public class NotificationJob
{
    private readonly BookingConfirmedHandler _handler;
    private readonly RabbitMqOptions _rabbitOptions;
    private readonly NotificationJobOptions _jobOptions;
    private readonly ILogger<NotificationJob> _logger;

    public NotificationJob(
        BookingConfirmedHandler handler,
        IOptions<RabbitMqOptions> rabbitOptions,
        IOptions<NotificationJobOptions> jobOptions,
        ILogger<NotificationJob> logger)
    {
        _handler = handler;
        _rabbitOptions = rabbitOptions.Value;
        _jobOptions = jobOptions.Value;
        _logger = logger;
    }

    public async Task<NotificationJobResult> RunAsync(CancellationToken cancellationToken = default)
    {
        var factory = new ConnectionFactory
        {
            HostName = _rabbitOptions.Host,
            Port = _rabbitOptions.Port,
            UserName = _rabbitOptions.Username,
            Password = _rabbitOptions.Password,
            ClientProvidedName = "CarRental.NotificationService job"
        };

        var connection = await factory.CreateConnectionAsync(cancellationToken);
        var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);

        try
        {
            // Sikrer at køen findes (første kørsel / tom RabbitMQ).
            await NotificationTopology.DeclareAsync(channel, NotificationTopology.BookingConfirmedQueue,
                [MessagingTopology.RoutingKeys.BookingConfirmed], cancellationToken);

            var processed = 0;
            var failed = 0;

            while (processed + failed < _jobOptions.MaxMessagesPerRun)
            {
                // Pull i stedet for push: hent én besked ad gangen, stop når køen er tom.
                var message = await channel.BasicGetAsync(NotificationTopology.BookingConfirmedQueue,
                    autoAck: false, cancellationToken);

                if (message is null)
                    break;

                try
                {
                    await _handler.HandleAsync(message.Body);
                    await channel.BasicAckAsync(message.DeliveryTag, multiple: false, cancellationToken);
                    processed++;
                }
                catch (Exception ex)
                {
                    // Ugyldig besked -> dead-letter-køen, så den ikke blokerer resten.
                    _logger.LogError(ex, "Failed to handle message {DeliveryTag}; sending to dead-letter queue",
                        message.DeliveryTag);
                    await channel.BasicNackAsync(message.DeliveryTag, multiple: false, requeue: false, cancellationToken);
                    failed++;
                }
            }

            _logger.LogInformation("Notification job finished: {Processed} processed, {Failed} failed", processed, failed);
            return new NotificationJobResult(processed, failed);
        }
        finally
        {
            await channel.CloseAsync(cancellationToken);
            await connection.CloseAsync(cancellationToken);
            channel.Dispose();
            connection.Dispose();
        }
    }
}