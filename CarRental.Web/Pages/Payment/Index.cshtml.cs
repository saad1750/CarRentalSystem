using System.ComponentModel.DataAnnotations;
using CarRental.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CarRental.Web.Pages.Payment;

// Betalingsside. Kan åbnes fra en booking med fx /Payment?bookingId=5&amount=1197.
// Kræver login, fordi Payment Service kun tager imod kald med en gyldig JWT.
[Authorize]
public class IndexModel : PageModel
{
    private readonly PaymentApiClient _payments;

    public IndexModel(PaymentApiClient payments)
    {
        _payments = payments;
    }

    public class InputModel
    {
        [Required(ErrorMessage = "Angiv booking-nummer.")]
        [Range(1, int.MaxValue, ErrorMessage = "Ugyldigt booking-nummer.")]
        public int? BookingId { get; set; }

        [Required(ErrorMessage = "Angiv beløb.")]
        [Range(typeof(decimal), "0.01", "1000000", ParseLimitsInInvariantCulture = true, ErrorMessage = "Beløbet skal være større end 0.")]
        public decimal? Amount { get; set; }

        // Laves én gang, når siden vises, og sendes med som skjult felt. Trykker brugeren
        // "Betal" to gange eller genindsender formularen, er nøglen den samme, så Payment
        // Service returnerer den eksisterende betaling (idempotens) i stedet for en ny.
        [Required]
        public string IdempotencyKey { get; set; } = string.Empty;
    }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public PaymentInfo? Result { get; private set; }
    public string? Error { get; private set; }

    public async Task OnGetAsync(int? bookingId, decimal? amount, CancellationToken ct)
    {
        Input = new InputModel
        {
            BookingId = bookingId,
            Amount = amount,
            IdempotencyKey = Guid.NewGuid().ToString()
        };

        // Kommer brugeren fra en booking, vises en eventuel eksisterende betaling med det samme.
        if (bookingId is > 0)
        {
            var existing = await _payments.GetByBookingAsync(bookingId.Value, ct);
            Result = existing.Payment;
        }
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (!ModelState.IsValid)
            return Page();

        var call = await _payments.PayAsync(Input.BookingId!.Value, Input.Amount!.Value, Input.IdempotencyKey, ct);
        Result = call.Payment;
        Error = call.Error;
        return Page();
    }

    public async Task<IActionResult> OnPostStatusAsync(CancellationToken ct)
    {
        ModelState.Clear();
        if (Input.BookingId is not > 0)
        {
            Error = "Angiv booking-nummer for at se status.";
        }
        else
        {
            var call = await _payments.GetByBookingAsync(Input.BookingId.Value, ct);
            Result = call.Payment;
            Error = call.Error;
        }

        if (string.IsNullOrEmpty(Input.IdempotencyKey))
            Input.IdempotencyKey = Guid.NewGuid().ToString();
        return Page();
    }

    public static (string Text, string Css) Describe(PaymentStatus status) => status switch
    {
        PaymentStatus.Succeeded => ("Betalt", "status-ok"),
        PaymentStatus.Failed => ("Afvist", "status-error"),
        PaymentStatus.Refunded => ("Refunderet", "status-info"),
        _ => ("Afventer", "status-pending")
    };
}
