using System.Collections.Concurrent;
using CarRental.NotificationService.Services;

namespace CarRental.NotificationService.Tests.Fakes;

// Falsk afsender til handler- og integrationstests: gemmer alt der "sendes".
public sealed class RecordingSender : INotificationSender
{
    public RecordingSender(string channel = "Email")
    {
        Channel = channel;
    }

    public string Channel { get; }

    public ConcurrentQueue<(string Recipient, string Subject, string Body)> Sent { get; } = new();

    public Task<bool> SendAsync(string recipient, string subject, string body)
    {
        Sent.Enqueue((recipient, subject, body));
        return Task.FromResult(true);
    }
}