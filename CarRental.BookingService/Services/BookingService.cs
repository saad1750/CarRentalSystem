using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CarRental.BookingService.Data;
using CarRental.BookingService.Models;
using CarRental.Shared.Enums;
using CarRental.Shared.Events;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CarRental.BookingService.Services;

// Gemmer bookinger i PostgreSQL via EF Core (BookingDbContext).
//
// Booking-sagaen: reservér bil -> betaling -> bekræft.
// Booking Service er orkestrator og holder styr på, hvor langt hver booking er nået:
//   1. Reservér bil (REST til Car Service)    -> booking gemmes som Pending med betalingsfrist
//   2. Betaling     (payment.* via RabbitMQ)  -> venter på Payment Service
//   3. Bekræft                                -> Confirmed, booking.confirmed sendes til Notification
// Fejler et trin, køres kompenserende handlinger, så bilen aldrig forbliver reserveret:
//   - bookingen kan ikke gemmes efter reservation  -> bilen frigives med det samme
//   - payment.failed                               -> Failed + bilen frigives
//   - ingen betaling inden fristen                 -> Failed + bilen frigives (BookingSagaWorker)
//   - Car Service svarer ikke ved frigivelse       -> CarReleasePending, prøves igen (BookingSagaWorker)
public class BookingService : IBookingService
{
    private readonly BookingDbContext _db;
    private readonly ICarServiceClient _carServiceClient;
    private readonly IUserServiceClient _userServiceClient;
    private readonly IEventPublisher _eventPublisher;
    private readonly TimeSpan _paymentTimeout;

    public BookingService(
        BookingDbContext db,
        ICarServiceClient carServiceClient,
        IUserServiceClient userServiceClient,
        IEventPublisher eventPublisher,
        IOptions<SagaOptions>? sagaOptions = null)
    {
        _db = db;
        _carServiceClient = carServiceClient;
        _userServiceClient = userServiceClient;
        _eventPublisher = eventPublisher;
        _paymentTimeout = TimeSpan.FromMinutes((sagaOptions?.Value ?? new SagaOptions()).PaymentTimeoutMinutes);
    }

    // Krav: booking af bil — tjekker duplikat, eligibility, tilgængelighed,
    // og reserverer bilen, i den rækkefølge, før noget gemmes.
    public async Task<BookingResult> CreateBookingAsync(int customerId, int carId, DateTime startDate, DateTime endDate,
        string? idempotencyKey = null)
    {
        // Idempotency: er nøglen set før, sendes den booking, den oprettede, igen.
        var requestHash = HashRequest(customerId, carId, startDate, endDate);
        if (idempotencyKey is not null)
        {
            var previous = await FindByIdempotencyKeyAsync(idempotencyKey, requestHash);
            if (previous is not null)
                return previous;
        }

        if (endDate <= startDate)
            return new BookingResult(false, "End date must be after start date.", null);

        // Krav: tjek om booking allerede findes.
        if (await HasOverlappingBookingAsync(customerId, carId, startDate, endDate))
            return new BookingResult(false, "An overlapping booking already exists for this car.", null);

        // Krav: 21+ og gyldigt kørekort.
        var eligibility = await _userServiceClient.CheckEligibilityAsync(customerId);
        if (eligibility is null || !eligibility.IsEligible)
            return new BookingResult(false, eligibility?.Reason ?? "Customer is not eligible to rent.", null);

        // Krav: realtidstjek af tilgængelighed.
        var availability = await _carServiceClient.CheckAvailabilityAsync(carId, startDate, endDate);
        if (availability is null || !availability.IsAvailable)
            return new BookingResult(false, "Car is not available for the selected period.", null);

        // Snapshot: bilinfo hentes, mens bilen stadig er ledig (før reservationen).
        var car = await _carServiceClient.GetCarDetailsAsync(carId);

        // Krav: først-til-mølle, aldrig double booking — atomisk hos Car Service.
        var reserved = await _carServiceClient.TryReserveAsync(carId, startDate, endDate);
        if (!reserved)
        {
            // Kom samme request to gange samtidig, kan den første lige have reserveret
            // bilen og gemt bookingen. Så sendes den booking i stedet for en fejl.
            if (idempotencyKey is not null)
            {
                var previous = await FindByIdempotencyKeyAsync(idempotencyKey, requestHash);
                if (previous is not null)
                    return previous;
            }

            return new BookingResult(false, "Car was just booked by another customer for this period.", null);
        }

        // Saga trin 1 er gennemført: bilen er reserveret. Nu venter bookingen på betaling.
        var now = DateTime.UtcNow;
        var booking = new Booking
        {
            CustomerId = customerId,
            CarId = carId,
            StartDate = startDate,
            EndDate = endDate,
            Status = BookingStatus.Pending,
            CreatedAt = now,
            PaymentDeadline = now + _paymentTimeout,

            // Snapshot: pris og bilinfo kopieres fra Car Service nu og ændres
            // ikke, selv hvis bilen senere ændres.
            PricePerDay = availability.PricePerDay,
            CarMake = car?.Make ?? string.Empty,
            CarModel = car?.Model ?? string.Empty,
            CarType = car?.Type ?? default,
            PickupLocation = car?.Location ?? string.Empty
        };
        booking.TotalPrice = booking.CalculateTotalPrice();

        _db.Bookings.Add(booking);

        // Bookingen og nøglen gemmes i samme SaveChanges (én transaktion),
        // så der aldrig findes en booking uden nøgle eller omvendt.
        if (idempotencyKey is not null)
        {
            _db.IdempotencyKeys.Add(new IdempotencyRecord
            {
                Key = idempotencyKey,
                RequestHash = requestHash,
                Booking = booking
            });
        }

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (Exception)
        {
            // Kompensation: bilen er reserveret i Car Service, men bookingen blev ikke
            // gemt (fx databasen er nede). Frigiv bilen, så den ikke er låst for evigt.
            await _carServiceClient.ReleaseAsync(carId, startDate, endDate);
            throw;
        }

        return new BookingResult(true, null, booking);
    }

    // Finder bookingen for en allerede brugt nøgle. Null hvis nøglen er ny.
    // Kun vellykkede oprettelser gemmer nøglen, så en afvist request kan prøves igen.
    private async Task<BookingResult?> FindByIdempotencyKeyAsync(string idempotencyKey, string requestHash)
    {
        var record = await _db.IdempotencyKeys.AsNoTracking().FirstOrDefaultAsync(r => r.Key == idempotencyKey);
        if (record is null)
            return null;

        if (record.RequestHash != requestHash)
            return new BookingResult(false, "This Idempotency-Key was already used for a different booking request.", null,
                IsConflict: true);

        var booking = await _db.Bookings.AsNoTracking().FirstAsync(b => b.Id == record.BookingId);
        return new BookingResult(true, null, booking, IsReplay: true);
    }

    // Samme kunde, bil og periode giver samme hash.
    private static string HashRequest(int customerId, int carId, DateTime startDate, DateTime endDate)
    {
        var text = string.Create(CultureInfo.InvariantCulture,
            $"{customerId}|{carId}|{startDate:yyyy-MM-ddTHH:mm:ss}|{endDate:yyyy-MM-ddTHH:mm:ss}");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    // Krav: tjek om booking allerede findes (overlap på samme bil).
    public Task<bool> HasOverlappingBookingAsync(int customerId, int carId, DateTime startDate, DateTime endDate)
    {
        return _db.Bookings.AnyAsync(b =>
            b.CarId == carId &&
            (b.Status == BookingStatus.Pending || b.Status == BookingStatus.Confirmed || b.Status == BookingStatus.PickedUp) &&
            startDate < b.EndDate && endDate > b.StartDate);
    }

    // Krav: booking-historik.
    public Task<List<Booking>> GetBookingHistoryAsync(int customerId)
    {
        return _db.Bookings.AsNoTracking()
            .Where(b => b.CustomerId == customerId)
            .OrderByDescending(b => b.CreatedAt)
            .ToListAsync();
    }

    // ---------- Personalets overblik ----------

    public async Task<PagedResult<Booking>> SearchBookingsAsync(BookingQuery query)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 100);

        var bookings = ApplyView(_db.Bookings.AsNoTracking(), query.View, query.DayUtc, query.NowUtc);

        if (!string.IsNullOrWhiteSpace(query.Search) || query.CustomerIds is { Count: > 0 })
        {
            var text = (query.Search ?? string.Empty).Trim().ToLower();
            var id = int.TryParse(text.TrimStart('#'), out var n) ? n : -1;
            var customerIds = (query.CustomerIds ?? Array.Empty<int>()).ToArray();

            bookings = bookings.Where(b =>
                (text != "" && (b.Id == id || b.CarMake.ToLower().Contains(text) || b.CarModel.ToLower().Contains(text)))
                || customerIds.Contains(b.CustomerId));
        }

        // Dagens lister i den rækkefølge, kunderne kommer; resten nyeste først.
        bookings = query.View switch
        {
            BookingViews.Pickups => bookings.OrderBy(b => b.StartDate).ThenBy(b => b.Id),
            BookingViews.Returns or BookingViews.Active or BookingViews.Overdue => bookings.OrderBy(b => b.EndDate).ThenBy(b => b.Id),
            _ => bookings.OrderByDescending(b => b.Id)
        };

        var total = await bookings.CountAsync();
        var items = await bookings.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        return new PagedResult<Booking>(items, page, pageSize, total);
    }

    public async Task<Dictionary<string, int>> CountBookingsByViewAsync(DateTime dayUtc, DateTime nowUtc)
    {
        var counts = new Dictionary<string, int>();
        foreach (var view in BookingViews.Names)
            counts[view] = await ApplyView(_db.Bookings.AsNoTracking(), view, dayUtc, nowUtc).CountAsync();
        return counts;
    }

    private static IQueryable<Booking> ApplyView(IQueryable<Booking> bookings, string? view, DateTime dayUtc, DateTime nowUtc)
    {
        var dayStart = dayUtc.Date;
        var dayEnd = dayStart.AddDays(1);

        return view switch
        {
            BookingViews.Pickups => bookings.Where(b =>
                (b.Status == BookingStatus.Pending || b.Status == BookingStatus.Confirmed)
                && b.StartDate >= dayStart && b.StartDate < dayEnd),
            BookingViews.Returns => bookings.Where(b =>
                b.Status == BookingStatus.PickedUp && b.EndDate >= dayStart && b.EndDate < dayEnd),
            BookingViews.Active => bookings.Where(b => b.Status == BookingStatus.PickedUp),
            BookingViews.Overdue => bookings.Where(b => b.Status == BookingStatus.PickedUp && b.EndDate < nowUtc),
            _ => bookings
        };
    }

    // ---------- Commutative handlers for betalings-events ----------
    // RabbitMQ kan levere events to gange og i forkert rækkefølge, fx payment.failed
    // fra et første betalingsforsøg efter payment.succeeded fra et andet, eller en
    // betaling, der først når frem efter betalingsfristen. Handlerne er derfor lavet,
    // så slutresultatet er det samme, uanset rækkefølgen:
    //   - Regel: en modtaget betaling vinder altid over en fejlet betaling.
    //   - Hvert event (PaymentId + type) behandles kun én gang.
    // succeeded -> failed  : Confirmed (failed ignoreres, betalingen er modtaget)
    // failed -> succeeded  : Confirmed (bilen tages tilbage, hvis den stadig er ledig)

    private const string PaymentSucceededType = "payment.succeeded";
    private const string PaymentFailedType = "payment.failed";

    // Kaldes når betalingen er gennemført (payment.succeeded).
    public async Task<BookingResult> ConfirmBookingAsync(int bookingId, int? paymentId = null)
    {
        var booking = await _db.Bookings.FirstOrDefaultAsync(b => b.Id == bookingId);
        if (booking is null)
            return new BookingResult(false, "Booking not found.", null);

        if (await IsAlreadyProcessedAsync(paymentId, PaymentSucceededType))
            return PaymentOutcome(booking);

        MarkAsProcessed(paymentId, PaymentSucceededType, bookingId);

        // Betalingen er sket, uanset hvad bookingens status er. Det huskes, så et
        // senere payment.failed ikke kan gøre bookingen Failed.
        booking.PaymentId ??= paymentId;
        booking.PaidAt ??= DateTime.UtcNow;

        var confirmedNow = false;
        switch (booking.Status)
        {
            case BookingStatus.Pending:
                booking.Status = BookingStatus.Confirmed;
                confirmedNow = true;
                break;

            case BookingStatus.Failed:
                // payment.failed eller timeout kom før betalingen. Betalingen vinder,
                // så bookingen gennemføres, hvis bilen kan beholdes eller tages tilbage.
                if (booking.CarReleasePending)
                {
                    // Bilen er aldrig blevet frigivet i Car Service, så den er stadig vores.
                    booking.CarReleasePending = false;
                    confirmedNow = true;
                }
                else if (await _carServiceClient.TryReserveAsync(booking.CarId, booking.StartDate, booking.EndDate))
                {
                    confirmedNow = true;
                }
                else
                {
                    // Bilen er booket af en anden i mellemtiden. Kunden skal have pengene tilbage.
                    booking.RefundRequired = true;
                }

                if (confirmedNow)
                {
                    booking.Status = BookingStatus.Confirmed;
                    booking.FailureReason = null;
                    booking.CancelledAt = null;
                }
                break;

            case BookingStatus.CancelledFree:
            case BookingStatus.CancelledWithFee:
                // Kunden annullerede, mens betalingen var på vej.
                booking.RefundRequired = true;
                break;

            // Confirmed, PickedUp, Completed: betalingen er allerede registreret. Intet at gøre.
        }

        await _db.SaveChangesAsync();

        // Krav: bekræftelse sendes asynkront, Notification Service-fejl må ikke ramme bookingen.
        // Sendes kun første gang bookingen bliver bekræftet, så kunden kun får én mail.
        if (confirmedNow)
        {
            await _eventPublisher.PublishBookingConfirmedAsync(new BookingConfirmedEvent
            {
                BookingId = booking.Id,
                CustomerId = booking.CustomerId,
                CarId = booking.CarId,
                StartDate = booking.StartDate,
                EndDate = booking.EndDate,
                TotalPrice = booking.TotalPrice
            });
        }

        return PaymentOutcome(booking);
    }

    // Krav: fejlet betaling annullerer reservationen (saga-kompensation).
    public async Task HandlePaymentFailedAsync(int bookingId, string? reason = null, int? paymentId = null)
    {
        var booking = await _db.Bookings.FirstOrDefaultAsync(b => b.Id == bookingId);
        if (booking is null)
            return;

        if (await IsAlreadyProcessedAsync(paymentId, PaymentFailedType))
            return;

        MarkAsProcessed(paymentId, PaymentFailedType, bookingId);

        // En modtaget betaling vinder. Og kun en ventende booking kan fejle,
        // så bilen frigives højst én gang.
        if (booking.PaidAt is not null || booking.Status != BookingStatus.Pending)
        {
            await _db.SaveChangesAsync();
            return;
        }

        await FailAndCompensateAsync(booking, string.IsNullOrWhiteSpace(reason) ? "Payment failed." : $"Payment failed: {reason}");
    }

    private async Task<bool> IsAlreadyProcessedAsync(int? paymentId, string eventType) =>
        paymentId is not null &&
        await _db.ProcessedPaymentEvents.AnyAsync(p => p.PaymentId == paymentId && p.EventType == eventType);

    // Gemmes sammen med bookingens ændringer i samme SaveChanges.
    private void MarkAsProcessed(int? paymentId, string eventType, int bookingId)
    {
        if (paymentId is null)
            return;

        _db.ProcessedPaymentEvents.Add(new ProcessedPaymentEvent
        {
            PaymentId = paymentId.Value,
            EventType = eventType,
            BookingId = bookingId
        });
    }

    private static BookingResult PaymentOutcome(Booking booking) =>
        booking.RefundRequired
            ? new BookingResult(false, $"Payment received, but the booking is {booking.Status}. Refund required.", booking)
            : new BookingResult(true, null, booking);

    // Saga-timeout: en booking, der ikke er betalt inden fristen, opgives, og bilen frigives.
    public async Task<int> ExpireOverdueBookingsAsync(DateTime now)
    {
        var overdue = await _db.Bookings
            .Where(b => b.Status == BookingStatus.Pending && b.PaymentDeadline < now)
            .ToListAsync();

        foreach (var booking in overdue)
            await FailAndCompensateAsync(booking, "Payment was not received in time.");

        return overdue.Count;
    }

    // Prøver igen at frigive biler, hvor Car Service ikke svarede sidst.
    public async Task<int> RetryCarReleasesAsync()
    {
        var pending = await _db.Bookings.Where(b => b.CarReleasePending).ToListAsync();

        var released = 0;
        foreach (var booking in pending)
        {
            if (await TryReleaseCarAsync(booking))
                released++;
        }

        return released;
    }

    // Kompensation: bookingen fejler, og bilen frigives i Car Service.
    // Status gemmes først, så bookingen er Failed, selv hvis frigivelsen fejler.
    private async Task FailAndCompensateAsync(Booking booking, string reason)
    {
        booking.Status = BookingStatus.Failed;
        booking.FailureReason = reason.Length > 200 ? reason[..200] : reason;
        booking.CancelledAt = DateTime.UtcNow;
        booking.CarReleasePending = true;
        await _db.SaveChangesAsync();

        await TryReleaseCarAsync(booking);
    }

    // Frigiver bilen. Lykkes det ikke, bliver CarReleasePending stående,
    // og BookingSagaWorker prøver igen senere.
    private async Task<bool> TryReleaseCarAsync(Booking booking)
    {
        booking.CarReleasePending = true;
        if (!await _carServiceClient.ReleaseAsync(booking.CarId, booking.StartDate, booking.EndDate))
        {
            await _db.SaveChangesAsync();
            return false;
        }

        booking.CarReleasePending = false;
        await _db.SaveChangesAsync();
        return true;
    }

    // Krav: gratis annullering op til 48 timer før, ellers 25% gebyr,
    // og ingen annullering efter afhentning.
    public async Task<BookingResult> CancelBookingAsync(int bookingId, int? requestedByCustomerId = null)
    {
        var booking = await _db.Bookings.FirstOrDefaultAsync(b => b.Id == bookingId);
        if (booking is null)
            return new BookingResult(false, "Booking not found.", null);

        // Security: en kunde må kun annullere sine egne bookinger.
        if (requestedByCustomerId is not null && booking.CustomerId != requestedByCustomerId)
            return new BookingResult(false, "You can only cancel your own bookings.", null, IsForbidden: true);

        if (!booking.CanBeCancelled)
            return new BookingResult(false, "Booking cannot be cancelled after pickup.", null);

        var now = DateTime.UtcNow;

        if (booking.IsWithinFreeCancellationWindow(now))
        {
            booking.Status = BookingStatus.CancelledFree;
            booking.CancellationFee = 0m;
        }
        else
        {
            booking.Status = BookingStatus.CancelledWithFee;
            booking.CancellationFee = booking.TotalPrice * 0.25m;
        }

        booking.CancelledAt = now;
        await _db.SaveChangesAsync();

        await TryReleaseCarAsync(booking);

        // Saga-kompensation: Payment Service refunderer det, kunden har betalt, minus gebyret.
        // Sendes altid: Payment Service håndterer også, at annulleringen kommer før betalingen
        // (commutative), og at samme event modtages to gange (idempotent).
        await _eventPublisher.PublishBookingCancelledAsync(new BookingCancelledEvent
        {
            BookingId = booking.Id,
            RefundAmount = booking.TotalPrice - (booking.CancellationFee ?? 0m)
        });

        return new BookingResult(true, null, booking);
    }

    // Personale: bekræft afhentning.
    public async Task<BookingResult> ConfirmPickupAsync(int bookingId)
    {
        var booking = await _db.Bookings.FirstOrDefaultAsync(b => b.Id == bookingId);
        if (booking is null)
            return new BookingResult(false, "Booking not found.", null);

        if (booking.Status != BookingStatus.Confirmed)
            return new BookingResult(false, "Only a confirmed booking can be picked up.", null);

        booking.Status = BookingStatus.PickedUp;
        await _db.SaveChangesAsync();
        return new BookingResult(true, null, booking);
    }

    // Personale: registrer aflevering.
    public async Task<BookingResult> RegisterReturnAsync(int bookingId)
    {
        var booking = await _db.Bookings.FirstOrDefaultAsync(b => b.Id == bookingId);
        if (booking is null)
            return new BookingResult(false, "Booking not found.", null);

        if (booking.Status != BookingStatus.PickedUp)
            return new BookingResult(false, "Only a picked-up booking can be returned.", null);

        booking.Status = BookingStatus.Completed;
        await _db.SaveChangesAsync();
        await TryReleaseCarAsync(booking);

        return new BookingResult(true, null, booking);
    }
}
