using System.Text;
using System.Text.Json;
using CarRental.NotificationService.Consumers;
using CarRental.NotificationService.Jobs;
using CarRental.NotificationService.Messaging;
using CarRental.NotificationService.Tests.Fakes;
using CarRental.Shared.Events;
using CarRental.Shared.Messaging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using Testcontainers.RabbitMq;
using NotificationSvc = CarRental.NotificationService.Services.NotificationService;

namespace CarRental.NotificationService.Tests;

// Integrationstest: NotificationJob (KEDA-udgaven) mod en RIGTIG RabbitMQ i Docker.
// Tester at jobbet tømmer køen, sender notifikationer, afslutter når køen er tom,
// overholder MaxMessagesPerRun, og at ugyldige beskeder ender i dead-letter-køen.
// Kræver Docker (kører i CI på ubuntu-latest, lokalt via Docker Desktop).
[TestFixture]
[Category("Integration")]
public class NotificationJobIntegrationTests
{
    private const string RabbitUser = "carrental";
    private const string RabbitPassword = "test";

    private RabbitMqContainer _rabbit = null!;
    private IConnection _connection = null!;
    private IChannel _channel = null!;
    private RecordingSender _sender = null!;

    [OneTimeSetUp]
    public async Task StartRabbitMq()
    {
        _rabbit = new RabbitMqBuilder()
            .WithImage("rabbitmq:3.13-management-alpine") // samme version som docker-compose
            .WithUsername(RabbitUser)
            .WithPassword(RabbitPassword)
            .Build();

        await _rabbit.StartAsync();

        var factory = new ConnectionFactory
        {
            HostName = _rabbit.Hostname,
            Port = _rabbit.GetMappedPublicPort(5672),
            UserName = RabbitUser,
            Password = RabbitPassword
        };
        _connection = await factory.CreateConnectionAsync();
        _channel = await _connection.CreateChannelAsync();

        // Samme topologi som servicen selv opretter.
        await NotificationTopology.DeclareAsync(_channel, NotificationTopology.BookingConfirmedQueue,
            [MessagingTopology.RoutingKeys.BookingConfirmed]);
    }

    [OneTimeTearDown]
    public async Task StopRabbitMq()
    {
        await _channel.CloseAsync();
        await _connection.CloseAsync();
        _channel.Dispose();
        _connection.Dispose();
        await _rabbit.DisposeAsync();
    }

    [SetUp]
    public async Task EmptyQueues()
    {
        _sender = new RecordingSender();
        await _channel.QueuePurgeAsync(NotificationTopology.BookingConfirmedQueue);
        await _channel.QueuePurgeAsync(MessagingTopology.DeadLetterQueue);
    }

    [Test]
    public async Task BookingConfirmedEvent_IsConsumed_AndNotificationIsSent()
    {
        await PublishAsync(new BookingConfirmedEvent { BookingId = 7, CustomerEmail = "lars@test.dk", TotalPrice = 837m });

        var result = await CreateJob().RunAsync();

        Assert.That(result, Is.EqualTo(new NotificationJobResult(Processed: 1, Failed: 0)));
        Assert.That(_sender.Sent.Single().Recipient, Is.EqualTo("lars@test.dk"));
        Assert.That(await MessageCountAsync(NotificationTopology.BookingConfirmedQueue), Is.EqualTo(0),
            "Beskeden skal være ack'et og fjernet fra køen");
    }

    [Test]
    public async Task EmptyQueue_JobFinishesImmediately()
    {
        // Vigtigt for ScaledJob: jobbet må ikke hænge og vente på beskeder.
        var runTask = CreateJob().RunAsync();
        var finished = await Task.WhenAny(runTask, Task.Delay(TimeSpan.FromSeconds(10)));

        Assert.That(finished, Is.SameAs(runTask), "Jobbet skal afslutte, når køen er tom");
        Assert.That(await runTask, Is.EqualTo(new NotificationJobResult(0, 0)));
    }

    [Test]
    public async Task InvalidMessage_GoesToDeadLetterQueue_AndValidMessagesStillProcessed()
    {
        await PublishRawAsync("dette er ikke json");
        await PublishAsync(new BookingConfirmedEvent { BookingId = 8, CustomerEmail = "mette@test.dk" });

        var result = await CreateJob().RunAsync();

        Assert.That(result, Is.EqualTo(new NotificationJobResult(Processed: 1, Failed: 1)));
        Assert.That(_sender.Sent.Single().Recipient, Is.EqualTo("mette@test.dk"));
        Assert.That(await WaitForMessageCountAsync(MessagingTopology.DeadLetterQueue, expected: 1), Is.EqualTo(1));
    }

    [Test]
    public async Task MoreMessagesThanMax_ProcessesOnlyMax_RestStaysInQueue()
    {
        for (var i = 1; i <= 5; i++)
            await PublishAsync(new BookingConfirmedEvent { BookingId = i, CustomerEmail = $"kunde{i}@test.dk" });

        var result = await CreateJob(maxMessagesPerRun: 3).RunAsync();

        Assert.That(result.Processed, Is.EqualTo(3));
        Assert.That(await MessageCountAsync(NotificationTopology.BookingConfirmedQueue), Is.EqualTo(2),
            "Resten bliver i køen, så KEDA starter et nyt job");
    }

    // ---------- helpers ----------

    private NotificationJob CreateJob(int maxMessagesPerRun = 100)
    {
        var notificationService = new NotificationSvc([_sender], NullLogger<NotificationSvc>.Instance, TimeSpan.Zero);
        var handler = new BookingConfirmedHandler(notificationService, NullLogger<BookingConfirmedHandler>.Instance);

        var rabbitOptions = Options.Create(new RabbitMqOptions
        {
            Host = _rabbit.Hostname,
            Port = _rabbit.GetMappedPublicPort(5672),
            Username = RabbitUser,
            Password = RabbitPassword
        });
        var jobOptions = Options.Create(new NotificationJobOptions { MaxMessagesPerRun = maxMessagesPerRun });

        return new NotificationJob(handler, rabbitOptions, jobOptions, NullLogger<NotificationJob>.Instance);
    }

    // Publicerer som Booking Service gør: til events-exchange med routing key "booking.confirmed".
    private Task PublishAsync(BookingConfirmedEvent evt) =>
        PublishRawAsync(JsonSerializer.Serialize(evt, new JsonSerializerOptions(JsonSerializerDefaults.Web)));

    private async Task PublishRawAsync(string json)
    {
        var props = new BasicProperties { Persistent = true, ContentType = "application/json" };
        await _channel.BasicPublishAsync(MessagingTopology.EventsExchange, MessagingTopology.RoutingKeys.BookingConfirmed,
            mandatory: false, basicProperties: props, body: Encoding.UTF8.GetBytes(json));
    }

    private async Task<uint> MessageCountAsync(string queue)
    {
        var ok = await _channel.QueueDeclarePassiveAsync(queue);
        return ok.MessageCount;
    }

    // Dead-lettering sker asynkront i RabbitMQ, så vent kort på at beskeden lander.
    private async Task<uint> WaitForMessageCountAsync(string queue, uint expected)
    {
        uint count = 0;
        for (var i = 0; i < 20; i++)
        {
            count = await MessageCountAsync(queue);
            if (count == expected) break;
            await Task.Delay(250);
        }
        return count;
    }
}