namespace CarRental.NotificationService.Services;

// Simuleret: skriver e-mailen i loggen i stedet for at sende den. En rigtig udbyder
// (fx SendGrid eller SMTP) kan sættes ind her uden at ændre resten af servicen.
public class EmailNotificationSender : INotificationSender
{
    private readonly ILogger<EmailNotificationSender> _logger;

    public EmailNotificationSender(ILogger<EmailNotificationSender> logger)
    {
        _logger = logger;
    }

    public string Channel => "Email";

    public Task<bool> SendAsync(string recipient, string subject, string body)
    {
        _logger.LogInformation("Email to {Recipient}: {Subject}\n{Body}", recipient, subject, body);
        return Task.FromResult(true);
    }
}
