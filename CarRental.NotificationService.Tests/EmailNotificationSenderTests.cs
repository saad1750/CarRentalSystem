using CarRental.NotificationService.Services;
using MailKit.Security;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CarRental.NotificationService.Tests;

// Unit-tests af SMTP-afsenderen uden en mailserver.
[TestFixture]
public class EmailNotificationSenderTests
{
    private static EmailNotificationSender CreateSut(SmtpOptions options) =>
        new(Options.Create(options), NullLogger<EmailNotificationSender>.Instance);

    [Test]
    public async Task NoSmtpHost_OnlyLogs_AndCountsAsSent()
    {
        var ok = await CreateSut(new SmtpOptions { Host = "" }).SendAsync("mette@test.dk", "Emne", "Tekst");

        Assert.That(ok, Is.True);
    }

    [Test]
    public async Task SmtpServerUnreachable_ReturnsFalse_SoItIsRetried()
    {
        // Port 1 på localhost: ingen server lytter, så forbindelsen afvises med det samme.
        var sut = CreateSut(new SmtpOptions { Host = "127.0.0.1", Port = 1, Security = SecureSocketOptions.None });

        var ok = await sut.SendAsync("mette@test.dk", "Emne", "Tekst");

        Assert.That(ok, Is.False);
    }
}

