using System.Security.Claims;
using CarRental.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CarRental.Web.Pages.Payment;

// Betalingsside. Åbnes fra "Mine bookinger" med /Payment?bookingId=5.
// Kunden kan ikke selv skrive booking-nummer eller beløb: bookingen hentes fra
// Booking Service, og beløbet er altid bookingens egen pris (TotalPrice).
// Uden bookingId vises en liste over kundens bookinger, der mangler betaling.
[Authorize(Roles = "Customer")]
public class IndexModel : PageModel
{
    private readonly PaymentApiClient _payments;
    private readonly BookingApiClient _bookings;

    public IndexModel(PaymentApiClient payments, BookingApiClient bookings)
    {
        _payments = payments;
        _bookings = bookings;
    }

    // Kun booking-nummer og idempotens-nøgle sendes med formularen (skjulte felter).
    // Beløbet sendes IKKE fra browseren.
    [BindProperty]
    public int BookingId { get; set; }

    // Laves én gang, når siden vises. Trykker brugeren "Betal" to gange, er nøglen den
    // samme, så Payment Service returnerer den eksisterende betaling (idempotens).
    [BindProperty]
    public string IdempotencyKey { get; set; } = string.Empty;

    public BookingInfo? Booking { get; private set; }
    public List<BookingInfo> Unpaid { get; private set; } = new();
    public PaymentInfo? Result { get; private set; }
    public string? Error { get; private set; }

    // Der kan kun betales for en booking, der afventer betaling og ikke allerede er betalt.
    public bool CanPay => Booking is { Status: BookingStatus.Pending }
                          && Result is not { Status: PaymentStatus.Succeeded };

    // Betalingen er gennemført: siden viser bekræftelsen (trin 4) i stedet for betalingsformularen.
    public bool IsPaid => Result is { Status: PaymentStatus.Succeeded or PaymentStatus.Refunded };

    // Booking Service bekræfter bookingen, når den har modtaget "payment.succeeded" via RabbitMQ.
    // Indtil da viser siden "Vi bekræfter din booking..." og opdaterer sig selv.
    public bool AwaitingConfirmation => Result is { Status: PaymentStatus.Succeeded }
                                        && Booking is { Status: BookingStatus.Pending };

    public async Task OnGetAsync(int? bookingId, CancellationToken ct)
    {
        IdempotencyKey = Guid.NewGuid().ToString();

        if (bookingId is not > 0)
        {
            await LoadUnpaidAsync(ct);
            return;
        }

        if (await LoadBookingAsync(bookingId.Value, ct))
            Result = (await _payments.GetByBookingAsync(bookingId.Value, ct)).Payment;
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(IdempotencyKey))
            IdempotencyKey = Guid.NewGuid().ToString();

        // Bookingen hentes igen på serveren, så ingen kan ændre beløbet i browseren.
        if (!await LoadBookingAsync(BookingId, ct))
            return Page();

        if (Booking!.Status != BookingStatus.Pending)
        {
            Error = "Denne booking afventer ikke betaling.";
            Result = (await _payments.GetByBookingAsync(BookingId, ct)).Payment;
            return Page();
        }

        var call = await _payments.PayAsync(Booking.Id, Booking.TotalPrice, IdempotencyKey, ct);

        // Betalt: videre til bekræftelsen med en almindelig GET (Post/Redirect/Get), så F5
        // ikke spørger om at sende formularen igen.
        if (call.Payment is { Status: PaymentStatus.Succeeded })
            return RedirectToPage(new { bookingId = Booking.Id });

        // Afvist: ny nøgle, så "Betal" igen bliver et nyt forsøg (samme nøgle ville give samme afvisning).
        ModelState.Remove(nameof(IdempotencyKey));
        IdempotencyKey = Guid.NewGuid().ToString();

        Result = call.Payment;
        Error = call.Error ?? (call.Payment?.FailureReason is { } reason
            ? $"Betalingen blev afvist: {reason}"
            : null);
        return Page();
    }

    // Finder bookingen blandt kundens egne bookinger. En andens booking kan ikke åbnes.
    private async Task<bool> LoadBookingAsync(int bookingId, CancellationToken ct)
    {
        var mine = await LoadMyBookingsAsync(ct);
        Booking = mine?.FirstOrDefault(b => b.Id == bookingId);
        if (Booking is not null)
            BookingId = Booking.Id;
        if (Booking is null && Error is null)
            Error = "Bookingen blev ikke fundet blandt dine bookinger.";
        return Booking is not null;
    }

    private async Task LoadUnpaidAsync(CancellationToken ct)
    {
        var mine = await LoadMyBookingsAsync(ct);
        if (mine is not null)
            Unpaid = mine.Where(b => b.Status == BookingStatus.Pending)
                .OrderByDescending(b => b.Id).ToList();
    }

    private async Task<List<BookingInfo>?> LoadMyBookingsAsync(CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var customerId))
        {
            Error = "Du skal logge ind igen.";
            return null;
        }

        try
        {
            // Historikken er paginéret; 100 er maks. pr. side og rigeligt til kundens egne bookinger.
            return (await _bookings.GetHistoryAsync(customerId, 1, 100, ct)).Items;
        }
        catch (HttpRequestException)
        {
            Error = "Kunne ikke hente dine bookinger lige nu.";
            return null;
        }
    }

    public static (string Text, string Css) Describe(PaymentStatus status) => status switch
    {
        PaymentStatus.Succeeded => ("Betalt", "status-ok"),
        PaymentStatus.Failed => ("Afvist", "status-error"),
        PaymentStatus.Refunded => ("Refunderet", "status-info"),
        _ => ("Afventer", "status-pending")
    };
}
