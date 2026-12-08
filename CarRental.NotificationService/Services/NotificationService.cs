using CarRental.Shared.Events;

namespace CarRental.NotificationService.Services;

// Krav: ingen egen database — retry-status holdes kun i memory.
public class NotificationService : INotificationService
{
    private const int MaxAttempts = 3;
    private static readonly TimeSpan DefaultDelayBetweenAttempts = TimeSpan.FromSeconds(2);

    // IEnumerable: én sender pr. kanal. I dag kun e-mail (kunder har intet telefonnummer).
    private readonly IEnumerable<INotificationSender> _senders;
    private readonly ILogger<NotificationService> _logger;
    private readonly TimeSpan _delayBetweenAttempts;
    private readonly IBookingInfoClient? _bookingInfo;

    // retryDelay kan sættes til TimeSpan.Zero i tests, så de ikke venter 2 sek. pr. forsøg.
    // DI kender ikke en TimeSpan og bruger derfor default (null -> 2 sek.).
    // bookingInfo slår kundens navn/mail og bilens navn op til kvitteringen (null i tests, der ikke bruger det).
    public NotificationService(
        IEnumerable<INotificationSender> senders,
        ILogger<NotificationService> logger,
        TimeSpan? retryDelay = null,
        IBookingInfoClient? bookingInfo = null)
    {
        _senders = senders;
        _logger = logger;
        _delayBetweenAttempts = retryDelay ?? DefaultDelayBetweenAttempts;
        _bookingInfo = bookingInfo;
    }

    // Krav: bekræftelse sendes som en kvittering på e-mail med booking, bil, periode og pris.
    // Siden Shared 2.1.0 sender Booking Service kundens navn og mail samt bilen med i eventet.
    // Mangler de (fx et ældre event, eller User Service var nede), slås de op her (IBookingInfoClient).
    public async Task NotifyBookingConfirmedAsync(BookingConfirmedEvent bookingConfirmed)
    {
        var recipient = bookingConfirmed.CustomerEmail;
        string? customerName = NullIfEmpty(bookingConfirmed.CustomerName);
        string? carName = NullIfEmpty($"{bookingConfirmed.CarMake} {bookingConfirmed.CarModel}".Trim());

        if (_bookingInfo is not null && (string.IsNullOrWhiteSpace(recipient) || customerName is null))
        {
            var customer = await _bookingInfo.GetCustomerAsync(bookingConfirmed.CustomerId);
            if (customer is not null)
            {
                customerName ??= customer.FullName;
                if (string.IsNullOrWhiteSpace(recipient))
                    recipient = customer.Email;
            }
        }

        if (_bookingInfo is not null && carName is null)
            carName = await _bookingInfo.GetCarNameAsync(bookingConfirmed.CarId);

        if (string.IsNullOrWhiteSpace(recipient))
        {
            // Uden adresse kan intet sendes. Bookingen er stadig bekræftet; beskeden ack'es alligevel.
            _logger.LogError("No email address for customer {CustomerId}, receipt for booking {BookingId} not sent",
                bookingConfirmed.CustomerId, bookingConfirmed.BookingId);
            return;
        }

        var subject = ReceiptBuilder.Subject(bookingConfirmed);
        var body = ReceiptBuilder.Body(bookingConfirmed, customerName, carName);

        foreach (var sender in _senders)
        {
            await SendWithRetryAsync(sender, recipient, subject, body);
        }
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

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