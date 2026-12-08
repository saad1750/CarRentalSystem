using MailKit.Security;

namespace CarRental.NotificationService.Services;

// Sektionen "Smtp" i appsettings.json (i Docker/Kubernetes: Smtp__Host, Smtp__Port ...).
// Er Host tom, sendes der ingen mails – de skrives kun i loggen (fx når servicen køres alene fra Rider).
// I docker compose peger Host på Mailpit, som fanger alle mails i en indbakke på http://localhost:8025.
// En rigtig udbyder (Gmail, Brevo, SendGrid ...) slås til ved kun at ændre disse indstillinger.
public class SmtpOptions
{
    public const string SectionName = "Smtp";

    public string? Host { get; set; }
    public int Port { get; set; } = 587;

    // Auto: SSL på port 465, ellers STARTTLS hvis serveren tilbyder det (Mailpit gør ikke).
    public SecureSocketOptions Security { get; set; } = SecureSocketOptions.Auto;

    // Brugernavn og kodeord må aldrig stå i koden eller git – kun i .env / Kubernetes Secret.
    public string? Username { get; set; }
    public string? Password { get; set; }

    public string From { get; set; } = "Car Rental <kvittering@carrental.dk>";
}
