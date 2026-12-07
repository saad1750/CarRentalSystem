using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using CarRental.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CarRental.Web.Pages.Account;

// Min profil. Kunder ser alder, kørekort og om de må leje – og kan udfylde/rette det.
// Krav: Google-kunder oprettes uden fødselsdato og kørekort og sendes hertil efter login
// (?complete=true), så 21+/kørekort-tjekket kan godkende deres bookinger.
[Authorize]
public class ProfileModel : PageModel
{
    private readonly UserApiClient _users;

    public ProfileModel(UserApiClient users)
    {
        _users = users;
    }

    public class InputModel
    {
        [Required(ErrorMessage = "Skriv dit navn.")]
        [StringLength(200)]
        public string FullName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Angiv fødselsdato.")]
        [DataType(DataType.Date)]
        public DateTime? DateOfBirth { get; set; }

        [Required(ErrorMessage = "Angiv kørekortnummer.")]
        [RegularExpression(Labels.LicencePattern, ErrorMessage = Labels.LicenceError)]
        public string DriversLicenceNumber { get; set; } = string.Empty;

        [Required(ErrorMessage = "Angiv udløbsdato for kørekort.")]
        [DataType(DataType.Date)]
        public DateTime? DriversLicenceExpiry { get; set; }
    }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    // ?complete=true – kommer direkte fra Google-login.
    [BindProperty(SupportsGet = true)]
    public bool Complete { get; set; }

    public CustomerInfo? Customer { get; private set; }
    public string? Role { get; private set; }
    public string? Error { get; private set; }

    [TempData] public string? Message { get; set; }

    public bool IsCustomer => Role == "Customer";
    public bool NeedsProfile => IsCustomer && Customer is { ProfileComplete: false };

    public async Task OnGetAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct) || Customer is null)
            return;

        // Udfyld formularen med det, vi har. Manglende datoer (år 0001) vises som tomme felter.
        Input = new InputModel
        {
            FullName = Customer.FullName,
            DateOfBirth = Customer.DateOfBirth.Year >= 1900 ? Customer.DateOfBirth : null,
            DriversLicenceNumber = Customer.DriversLicenceNumber,
            DriversLicenceExpiry = Customer.DriversLicenceExpiry.Year >= 1900 ? Customer.DriversLicenceExpiry : null
        };
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct) || Customer is null)
            return Page();

        if (!ModelState.IsValid)
            return Page();

        var result = await _users.UpdateProfileAsync(Customer.Id, new
        {
            fullName = Input.FullName,
            dateOfBirth = Input.DateOfBirth!.Value.Date,
            driversLicenceNumber = Input.DriversLicenceNumber,
            driversLicenceExpiry = Input.DriversLicenceExpiry!.Value.Date
        }, ct);

        if (result.Value is not { } updated)
        {
            Error = result.Error;
            return Page();
        }

        // Opdater login-cookien (navn og profil-status), så banneret forsvinder med det samme.
        var current = await HttpContext.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            AuthApiClient.WithProfile(User, updated.FullName, updated.ProfileComplete),
            current.Properties ?? new AuthenticationProperties());

        // Kom kunden fra Google-login og må nu leje, går vi direkte videre til biloversigten.
        if (updated.IsEligibleToRent && Complete)
            return RedirectToPage("/Cars/Index");

        Message = updated.IsEligibleToRent
            ? "Profilen er gemt. Du kan nu booke en bil."
            : "Profilen er gemt, men du opfylder ikke kravene for at leje (21+ år og gyldigt kørekort).";

        return RedirectToPage();
    }

    // Henter kunden fra User Service. false = kunne ikke hente (Error er sat).
    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        Role = User.FindFirstValue(ClaimTypes.Role);
        if (!IsCustomer || !int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
            return true;

        var result = await _users.GetCustomerAsync(id, ct);
        Customer = result.Value;
        Error = result.Error;
        return result.Ok;
    }
}
