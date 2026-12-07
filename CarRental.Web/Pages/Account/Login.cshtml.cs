using System.ComponentModel.DataAnnotations;
using CarRental.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CarRental.Web.Pages.Account;

[AllowAnonymous]
public class LoginModel : PageModel
{
    private readonly AuthApiClient _authApi;
    private readonly IAuthenticationSchemeProvider _schemes;
    private readonly ILogger<LoginModel> _logger;

    public LoginModel(AuthApiClient authApi, IAuthenticationSchemeProvider schemes, ILogger<LoginModel> logger)
    {
        _authApi = authApi;
        _schemes = schemes;
        _logger = logger;
    }

    public class InputModel
    {
        [Required(ErrorMessage = "Skriv din email.")]
        [EmailAddress(ErrorMessage = "Ugyldig email.")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "Skriv dit kodeord.")]
        public string Password { get; set; } = string.Empty;
    }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public string? ErrorMessage { get; private set; }
    public bool GoogleEnabled { get; private set; }

    public async Task OnGetAsync(string? error)
    {
        await LoadGoogleAsync();

        if (error == "google")
            ErrorMessage = "Google-login mislykkedes. Prøv igen.";
    }

    // Email + kodeord -> User Service (via gateway) -> JWT -> login-cookie.
    public async Task<IActionResult> OnPostAsync()
    {
        await LoadGoogleAsync();

        if (!ModelState.IsValid)
            return Page();

        LoginResult? result;
        string? loginError;
        try
        {
            (result, loginError) = await _authApi.LoginAsync(Input.Email, Input.Password, HttpContext.RequestAborted);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Kunne ikke nå API Gateway.");
            ErrorMessage = "Login-tjenesten svarer ikke lige nu. Prøv igen om lidt.";
            return Page();
        }

        if (result is null)
        {
            ErrorMessage = loginError ?? "Forkert email eller kodeord.";
            return Page();
        }

        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            AuthApiClient.CreatePrincipal(result),
            new AuthenticationProperties { ExpiresUtc = result.ExpiresAt });

        // Kort bekræftelse nederst på skærmen (Shared/_Toast.cshtml).
        TempData["Toast"] = $"Du er logget ind. Velkommen, {AuthApiClient.FirstName(result.User.FullName)}!";

        if (!result.User.ProfileComplete)
            return LocalRedirect(AuthApiClient.CompleteProfileUrl);

        // Personale lander på deres arbejdsside; kunder der, hvor de kom fra (eller forsiden).
        var isStaff = result.User.Role is "Admin" or "Employee";
        if (isStaff && string.IsNullOrEmpty(ReturnUrl))
            return RedirectToPage("/Staff/Index");

        return LocalRedirect(SafeReturnUrl());
    }

    // Starter OpenID Connect-flowet hos Google. Resten sker i OnTokenValidated i Program.cs.
    public IActionResult OnPostGoogle()
    {
        var properties = new AuthenticationProperties { RedirectUri = SafeReturnUrl() };
        return Challenge(properties, GoogleScheme.Name);
    }

    private async Task LoadGoogleAsync() =>
        GoogleEnabled = await _schemes.GetSchemeAsync(GoogleScheme.Name) is not null;

    // Undgår "open redirect": kun lokale adresser er tilladt.
    private string SafeReturnUrl() =>
        !string.IsNullOrEmpty(ReturnUrl) && Url.IsLocalUrl(ReturnUrl) ? ReturnUrl : "/";
}
