using System.Globalization;
using CarRental.Shared.Events;

namespace CarRental.NotificationService.Services;

// Krav: ingen egen database — retry-status holdes kun i memory.
public class NotificationService : INotificationService
{
    private const int MaxAttempts = 3;
    private static readonly TimeSpan DefaultDelayBetweenAttempts = TimeSpan.FromSeconds(2);

    // IEnumerable: én sender pr. kanal. I dag kun e-mail (kunder har intet telefonnummer);
    // en ny kanal (fx SMS) tilføjes med en ny INotificationSender i Program.cs.
    private readonly IEnumerable<INotificationSender> _senders;
    private readonly ILogger<NotificationService> _logger;
    private readonly TimeSpan _delayBetweenAttempts;

    // retryDelay kan sættes til TimeSpan.Zero i tests, så de ikke venter 2 sek. pr. forsøg.
    // DI kender ikke en TimeSpan og bruger derfor default (null -> 2 sek.).
    public NotificationService(
        IEnumerable<INotificationSender> senders,
        ILogger<NotificationService> logger,
        TimeSpan? retryDelay = null)
    {
        _senders = senders;
        _logger = logger;
        _delayBetweenAttempts = retryDelay ?? DefaultDelayBetweenAttempts;
    }

    // Krav: bekræftelse sendes via email/SMS.
    public async Task NotifyBookingConfirmedAsync(BookingConfirmedEvent bookingConfirmed)
    {
        if (string.IsNullOrWhiteSpace(bookingConfirmed.CustomerEmail))
        {
            // Fx hvis User Service var nede, da bookingen blev bekræftet. Bookingen er stadig gyldig.
            _logger.LogWarning("Booking {BookingId} has no customer e-mail – confirmation not sent", bookingConfirmed.BookingId);
            return;
        }

        var (subject, body) = ComposeConfirmation(bookingConfirmed);

        foreach (var sender in _senders)
        {
            await SendWithRetryAsync(sender, bookingConfirmed.CustomerEmail, subject, body);
        }
    }

    private static readonly CultureInfo Danish = CultureInfo.GetCultureInfo("da-DK");

    // Bekræftelsen på dansk. Tider vises i dansk tid (afhentning og aflevering er kl. 10:00).
    // ':' står i anførselstegn, fordi dansk kultur ellers skriver klokkeslæt som 10.00.
    public static (string Subject, string Body) ComposeConfirmation(BookingConfirmedEvent b)
    {
        var car = $"{b.CarMake} {b.CarModel}".Trim();
        if (car.Length == 0)
            car = $"bil {b.CarId}";
        var greeting = string.IsNullOrWhiteSpace(b.CustomerName) ? "Hej" : $"Hej {b.CustomerName}";
        var place = string.IsNullOrWhiteSpace(b.PickupLocation) ? "" : $", {b.PickupLocation}";

        var subject = $"Din booking af {car} er bekræftet (booking {b.BookingId})";
        var body =
            $"{greeting}\n\n" +
            $"Tak for din booking. Din betaling er modtaget, og bilen er reserveret til dig.\n\n" +
            $"Booking: {b.BookingId}\n" +
            $"Bil: {car}\n" +
            $"Afhentning: {ToDanishTime(b.StartDate).ToString("dd-MM-yyyy 'kl.' HH':'mm", Danish)}{place}\n" +
            $"Aflevering: {ToDanishTime(b.EndDate).ToString("dd-MM-yyyy 'kl.' HH':'mm", Danish)}\n" +
            $"Pris i alt: {b.TotalPrice.ToString("N2", Danish)} kr.\n\n" +
            "Husk dit kørekort og billed-ID, når du henter bilen. Du kan annullere gratis indtil 48 timer før afhentning.\n\n" +
            "Venlig hilsen\nCarRental";

        return (subject, body);
    }

    // Booking Service gemmer tider i UTC. Findes tidszonen ikke (fx i en minimal container), bruges UTC.
    private static DateTime ToDanishTime(DateTime utc)
    {
        try
        {
            var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Copenhagen");
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);
        }
        catch (TimeZoneNotFoundException)
        {
            return utc;
        }
    }

    // Krav: fejlet afsendelse prøves igen, uden at påvirke bookingen.
    private async Task SendWithRetryAsync(INotificationSender sender, string recipient, string subject, string body)
    {
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            var success = await sender.SendAsync(recipient, subject, body);

            if (success)
                return;

            _logger.LogWarning(
                "{Channel} notification attempt {Attempt}/{Max} failed for {Recipient}",
                sender.Channel, attempt, MaxAttempts, recipient);

            if (attempt < MaxAttempts)
                await Task.Delay(_delayBetweenAttempts);
        }

        _logger.LogError(
            "{Channel} notification permanently failed for {Recipient} after {Max} attempts",
            sender.Channel, recipient, MaxAttempts);
    }
}