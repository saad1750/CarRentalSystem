using CarRental.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CarRental.Web.Pages.Staff;

// Personalets overblik (Admin/Employee): dagens afhentninger og afleveringer, biler ude nu,
// forsinkede og alle bookinger. Bookinger bekræftes automatisk af betalingen (saga) –
// personalet registrerer udlevering og aflevering og håndterer undtagelser.
[Authorize(Roles = "Admin,Employee")]
public class IndexModel : PageModel
{
    private const int PageSize = 15;

    private readonly UserApiClient _users;
    private readonly BookingApiClient _bookings;
    private readonly PaymentApiClient _payments;
    private readonly CarApiClient _cars;

    public IndexModel(UserApiClient users, BookingApiClient bookings, PaymentApiClient payments, CarApiClient cars)
    {
        _users = users;
        _bookings = bookings;
        _payments = payments;
        _cars = cars;
    }

    public static readonly (string Key, string Label, string Hint)[] Views =
    {
        ("pickups", "Afhentes i dag", "Kunder der kommer og henter i dag. Tjek kørekort og ID, gennemgå bilen og giv nøglerne."),
        ("returns", "Afleveres i dag", "Biler der kommer tilbage i dag. Tjek for skader, benzin og kilometer."),
        ("active", "Ude nu", "Alle biler der er udleveret og endnu ikke afleveret."),
        ("overdue", "Forsinkede", "Skulle være afleveret, men er det ikke. Kontakt kunden."),
        ("all", "Alle bookinger", "Hele bookinglisten, nyeste først.")
    };

    [BindProperty(SupportsGet = true, Name = "view")] public string Tab { get; set; } = "pickups";
    [BindProperty(SupportsGet = true)] public string? Search { get; set; }
    [BindProperty(SupportsGet = true, Name = "p")] public int PageNumber { get; set; } = 1;

    public BookingPage Result { get; private set; } = new(new(), 0, 1, PageSize);
    public Dictionary<string, int> Counts { get; private set; } = new();
    public Dictionary<int, CustomerInfo> Customers { get; private set; } = new();

    // Krav (admin): betalingsstatus for bookingerne. Hentes fra Payment Service for hele siden på én gang.
    public Dictionary<int, PaymentInfo> Payments { get; private set; } = new();
    public string? Error { get; private set; }

    [TempData] public string? ActionError { get; set; }

    public string CurrentHint => Views.FirstOrDefault(v => v.Key == Tab).Hint ?? "";

    public async Task OnGetAsync(CancellationToken ct)
    {
        if (Views.All(v => v.Key != Tab))
            Tab = "pickups";

        // Kundernes navn og "må leje" ligger i User Service. Bruges til visning og til at søge på navn.
        var customers = await _users.GetAllCustomersAsync(ct);
        Customers = (customers.Value ?? new()).ToDictionary(c => c.Id);
        Error = customers.Error;

        var text = Search?.Trim() ?? "";
        var matchingCustomers = text.Length < 2
            ? Enumerable.Empty<int>()
            : Customers.Values
                .Where(c => c.FullName.Contains(text, StringComparison.OrdinalIgnoreCase)
                            || c.Email.Contains(text, StringComparison.OrdinalIgnoreCase))
                .Select(c => c.Id);

        try
        {
            Result = await _bookings.SearchAsync(Tab, text, matchingCustomers, Math.Max(1, PageNumber), PageSize, ct);
            Counts = await _bookings.GetSummaryAsync(ct);
        }
        catch (HttpRequestException)
        {
            Error ??= "Kunne ikke hente bookinger lige nu.";
        }

        // Betalingerne er "nice to have" på siden: er Payment Service nede, vises bookingerne stadig.
        try
        {
            Payments = await _payments.GetByBookingsAsync(Result.Items.Select(b => b.Id), ct);
        }
        catch (HttpRequestException)
        {
            Error ??= "Betalingsstatus kunne ikke hentes lige nu.";
        }
    }

    // command: "confirm", "pickup", "return", "return-maintenance" eller "cancel".
    // "return-maintenance": bilen modtages, men har en skade og sættes på værksted (krav: personale opdaterer bilens status).
    public async Task<IActionResult> OnPostActionAsync(int bookingId, string command, CancellationToken ct)
    {
        // done = beskeden, personalet ser bagefter (toast).
        var (result, done) = command switch
        {
            "confirm" => (await _bookings.ConfirmAsync(bookingId, ct), $"Booking {bookingId} er bekræftet."),
            "pickup" => (await _bookings.PickupAsync(bookingId, ct), $"Bilen er udleveret til kunden (booking {bookingId})."),
            "return" => (await _bookings.ReturnAsync(bookingId, ct),
                $"Bilen er modtaget retur. Booking {bookingId} er afsluttet, og bilen kan bookes igen."),
            "return-maintenance" => (await _bookings.ReturnAsync(bookingId, ct),
                $"Bilen er modtaget retur og sat på værksted. Booking {bookingId} er afsluttet."),
            "cancel" => (await _bookings.CancelAsync(bookingId, ct), $"Booking {bookingId} er annulleret."),
            _ => (new BookingCallResult(null, "Ukendt handling."), "")
        };

        if (result.Booking is not null && command == "return-maintenance")
        {
            // Bookingen er afsluttet; nu sættes bilen på værksted, så den ikke kan bookes.
            var status = await _cars.SetStatusAsync(result.Booking.CarId, CarStatus.InMaintenance, ct);
            if (!status.Ok)
            {
                ActionError = $"Bilen er modtaget, men kunne ikke sættes på værksted: {status.Error} Gør det under Flåde.";
                return RedirectToPage(new { view = Tab, search = Search, p = PageNumber });
            }
        }

        if (result.Booking is not null)
            TempData["Toast"] = done;
        else
            ActionError = result.Error;

        return RedirectToPage(new { view = Tab, search = Search, p = PageNumber });
    }

    public CustomerInfo? CustomerOf(BookingInfo b) => Customers.GetValueOrDefault(b.CustomerId);

    public PaymentInfo? PaymentOf(BookingInfo b) => Payments.GetValueOrDefault(b.Id);

    // Teksten i bekræftelsesboksen ved "Udlever": det, kunden har oplyst, så medarbejderen kan
    // sammenligne med det fysiske kørekort. Nummeret kan kun tjekkes for format online –
    // den rigtige kontrol sker her ved skranken (se rapporten).
    public string PickupConfirmText(BookingInfo b)
    {
        var car = $"{b.CarMake} {b.CarModel}";
        var customer = CustomerOf(b);
        if (customer is null)
            return $"Udlever {car}? Tjek kundens fysiske kørekort og ID, og gennemgå bilen for skader sammen med kunden.";

        var lines = new List<string>
        {
            $"Udlever {car} til {customer.FullName}?",
            "",
            "Tjek kundens fysiske kørekort og ID:",
            $"• Navn: {customer.FullName}",
            $"• Født: {customer.DateOfBirth:dd-MM-yyyy} ({customer.Age} år)",
            $"• Kørekortnr.: {customer.DriversLicenceNumber}",
            $"• Gyldigt til: {customer.DriversLicenceExpiry:dd-MM-yyyy}"
        };

        if (customer.DriversLicenceExpiry.Date < b.EndDate.ToLocalTime().Date)
            lines.AddRange(new[] { "", "ADVARSEL: Kørekortet udløber før afleveringen. Bilen må ikke udleveres." });
        if (customer.Age < 21)
            lines.AddRange(new[] { "", "ADVARSEL: Kunden er under 21 år. Bilen må ikke udleveres." });

        lines.Add("");
        lines.Add("Gennemgå bilen for skader sammen med kunden.");
        return string.Join("\n", lines);
    }

    public static bool IsOverdue(BookingInfo b) =>
        b.Status == BookingStatus.PickedUp && b.EndDate.ToUniversalTime() < DateTime.UtcNow;
}
