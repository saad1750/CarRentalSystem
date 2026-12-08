using MailKit.Net.Smtp;
using Microsoft.Extensions.Options;
using MimeKit;

namespace CarRental.NotificationService.Services;

// Sender kvitteringen som en rigtig email over SMTP (MailKit).
// Returnerer false ved fejl (server nede, forkert login osv.), så NotificationService prøver igen.
public class EmailNotificationSender : INotificationSender
{
    private readonly SmtpOptions _options;
    private readonly ILogger<EmailNotificationSender> _logger;

    public EmailNotificationSender(IOptions<SmtpOptions> options, ILogger<EmailNotificationSender> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public string Channel => "Email";

    public async Task<bool> SendAsync(string recipient, string subject, string body)
    {
        if (string.IsNullOrWhiteSpace(_options.Host))
        {
            // Ingen SMTP-server sat op: skriv kun i loggen.
            _logger.LogInformation("Email to {Recipient}: {Subject} (SMTP not configured, logged only)", recipient, subject);
            return true;
        }

        try
        {
            var message = new MimeMessage();
            message.From.Add(MailboxAddress.Parse(_options.From));
            message.To.Add(MailboxAddress.Parse(recipient));
            message.Subject = subject;
            message.Body = new TextPart("plain") { Text = body };

            using var client = new SmtpClient { Timeout = 15_000 };
            await client.ConnectAsync(_options.Host, _options.Port, _options.Security);

            if (!string.IsNullOrEmpty(_options.Username))
                await client.AuthenticateAsync(_options.Username, _options.Password);

            await client.SendAsync(message);
            await client.DisconnectAsync(true);

            _logger.LogInformation("Email to {Recipient}: {Subject} (sent via {Host})", recipient, subject, _options.Host);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Email to {Recipient} could not be sent via {Host}", recipient, _options.Host);
            return false;
        }
    }
}
