using System.Net.Http.Json;
using System.Text.Json;
using CarRental.NotificationService.Services;
using CarRental.Shared.Events;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using MailKit.Security;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CarRental.NotificationService.Tests;

// Integrationstest: kvitteringen sendes som en RIGTIG email over SMTP til Mailpit i Docker,
// og Mailpits API bruges til at tjekke, at mailen er kommet frem med det rigtige indhold.
// Kræver Docker (kører i CI på ubuntu-latest, lokalt via Docker Desktop).
[TestFixture]
[Category("Integration")]
public class EmailReceiptIntegrationTests
{
    private IContainer _mailpit = null!;
    private HttpClient _mailpitApi = null!;

    [OneTimeSetUp]
    public async Task StartMailpit()
    {
        _mailpit = new ContainerBuilder()
            .WithImage("axllent/mailpit:latest") // samme image som docker-compose
            .WithPortBinding(1025, true)         // SMTP
            .WithPortBinding(8025, true)         // web/API
            .WithWaitStrategy(Wait.ForUnixContainer()
                .UntilHttpRequestIsSucceeded(r => r.ForPort(8025).ForPath("/api/v1/messages")))
            .Build();

        await _mailpit.StartAsync();

        _mailpitApi = new HttpClient
        {
            BaseAddress = new Uri($"http://{_mailpit.Hostname}:{_mailpit.GetMappedPublicPort(8025)}/")
        };
    }

    [OneTimeTearDown]
    public async Task StopMailpit()
    {
        _mailpitApi.Dispose();
        await _mailpit.DisposeAsync();
    }

    [Test]
    public async Task Receipt_IsDeliveredAsRealEmail_WithBookingDetails()
    {
        var booking = new BookingConfirmedEvent
        {
            BookingId = 42, CustomerId = 2, CarId = 7,
            StartDate = new DateTime(2026, 12, 1), EndDate = new DateTime(2026, 12, 4), TotalPrice = 3297m
        };
        var sender = new EmailNotificationSender(
            Options.Create(new SmtpOptions
            {
                Host = _mailpit.Hostname,
                Port = _mailpit.GetMappedPublicPort(1025),
                Security = SecureSocketOptions.None
            }),
            NullLogger<EmailNotificationSender>.Instance);

        var ok = await sender.SendAsync("mette@test.dk",
            ReceiptBuilder.Subject(booking), ReceiptBuilder.Body(booking, "Mette Hansen", "BMW 5 Series"));

        Assert.That(ok, Is.True);

        var message = await WaitForMessageAsync("Kvittering for din booking #42");
        Assert.That(message.GetProperty("To")[0].GetProperty("Address").GetString(), Is.EqualTo("mette@test.dk"));

        var full = await _mailpitApi.GetFromJsonAsync<JsonElement>($"api/v1/message/{message.GetProperty("ID").GetString()}");
        var text = full.GetProperty("Text").GetString();
        Assert.That(text, Does.Contain("BMW 5 Series"));
        Assert.That(text, Does.Contain("3.297,00 kr."));
    }

    // Mailpit gemmer mailen et øjeblik efter SMTP-svaret, så der ventes kort på den.
    private async Task<JsonElement> WaitForMessageAsync(string subject)
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            var list = await _mailpitApi.GetFromJsonAsync<JsonElement>("api/v1/messages");
            foreach (var message in list.GetProperty("messages").EnumerateArray())
            {
                if (message.GetProperty("Subject").GetString() == subject)
                    return message;
            }

            await Task.Delay(100);
        }

        Assert.Fail($"Mail with subject '{subject}' did not arrive in Mailpit");
        return default;
    }
}
