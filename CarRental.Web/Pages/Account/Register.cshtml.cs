using System.ComponentModel.DataAnnotations;
using CarRental.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CarRental.Web.Pages.Account;

// Opret kunde-konto. User Service logger kunden ind med det samme (JWT -> login-cookie).
[AllowAnonymous]
public class RegisterModel : PageModel
{
    private readonly AuthApiClient _authApi;

    public RegisterModel(AuthApiClient authApi)
    {
        _authApi = authApi;
    }

    public class InputModel
    {
        [Required(ErrorMessage = "Skriv dit navn.")]
        public string FullName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Skriv din email.")]
        [EmailAddress(ErrorMessage = "Ugyldig email.")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "Vælg et kodeord.")]
        [MinLength(8, ErrorMessage = "Kodeordet skal være mindst 8 tegn.")]
        [MaxLength(64, ErrorMessage = "Kodeordet må højst være 64 tegn.")]
        public string Password { get; set; } = string.Empty;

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

    public string? ErrorMessage { get; private set; }

    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid)
            return Page();

        (LoginResult? Result, string? Error) response;
        try
        {
            response = await _authApi.RegisterAsync(new
            {
                fullName = Input.FullName,
                email = Input.Email,
                password = Input.Password,
                dateOfBirth = Input.DateOfBirth!.Value.Date,
                driversLicenceNumber = Input.DriversLicenceNumber,
                driversLicenceExpiry = Input.DriversLicenceExpiry!.Value.Date
            }, HttpContext.RequestAborted);
        }
        catch (HttpRequestException)
        {
            ErrorMessage = "Tjenesten svarer ikke lige nu. Prøv igen om lidt.";
            return Page();
        }

        if (response.Result is null)
        {
            ErrorMessage = response.Error;
            return Page();
        }

        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            AuthApiClient.CreatePrincipal(response.Result),
            new AuthenticationProperties { ExpiresUtc = response.Result.ExpiresAt });

        TempData["Toast"] = $"Din konto er oprettet. Velkommen, {AuthApiClient.FirstName(response.Result.User.FullName)}!";
        return RedirectToPage("/Cars/Index");
    }
}
