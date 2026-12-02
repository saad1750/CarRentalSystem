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
        var reserved = await _carServiceClient.TryReserveAsync(carId);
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

            return new BookingResult(false, "Car was just reserved by another customer.", null);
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
            await _carServiceClient.ReleaseAsync(carId);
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

    // Kaldes efter vellykket betaling.
    // Idempotent: RabbitMQ leverer "mindst én gang", så samme payment.succeeded kan komme
    // to gange. En allerede bekræftet booking bekræftes ikke igen (og sender ikke en ny mail).
    public async Task<BookingResult> ConfirmBookingAsync(int bookingId)
    {
        var booking = await _db.Bookings.FirstOrDefaultAsync(b => b.Id == bookingId);
        if (booking is null)
            return new BookingResult(false, "Booking not found.", null);

        if (booking.Status == BookingStatus.Confirmed)
            return new BookingResult(true, null, booking);

        if (booking.Status != BookingStatus.Pending)
            return new BookingResult(false, $"Booking cannot be confirmed in status {booking.Status}.", null);

        booking.Status = BookingStatus.Confirmed;
        await _db.SaveChangesAsync();

        // Krav: bekræftelse sendes asynkront, Notification Service-fejl må ikke ramme bookingen.
        await _eventPublisher.PublishBookingConfirmedAsync(new BookingConfirmedEvent
        {
            BookingId = booking.Id,
            CustomerId = booking.CustomerId,
            CarId = booking.CarId,
            StartDate = booking.StartDate,
            EndDate = booking.EndDate,
            TotalPrice = booking.TotalPrice
        });

        return new BookingResult(true, null, booking);
    }

    // Krav: fejlet betaling annullerer reservationen (saga-kompensation).
    // Idempotent: kun en ventende booking kan fejle, så bilen frigives højst én gang.
    public async Task HandlePaymentFailedAsync(int bookingId, string? reason = null)
    {
        var booking = await _db.Bookings.FirstOrDefaultAsync(b => b.Id == bookingId);
        if (booking is null || booking.Status != BookingStatus.Pending)
            return;

        await FailAndCompensateAsync(booking, string.IsNullOrWhiteSpace(reason) ? "Payment failed." : $"Payment failed: {reason}");
    }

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
        if (!await _carServiceClient.ReleaseAsync(booking.CarId))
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
    public async Task<BookingResult> CancelBookingAsync(int bookingId)
    {
        var booking = await _db.Bookings.FirstOrDefaultAsync(b => b.Id == bookingId);
        if (booking is null)
            return new BookingResult(false, "Booking not found.", null);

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
