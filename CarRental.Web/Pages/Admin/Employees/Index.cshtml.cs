using System.ComponentModel.DataAnnotations;
using CarRental.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CarRental.Web.Pages.Admin.Employees;

// Admin: se, opret, ret og slet medarbejdere. Admin findes fra start og kan ikke oprettes her.
// User Service sætter rollen til Employee og kræver selv Admin-rollen (403 for alle andre).
[Authorize(Roles = "Admin")]
public class IndexModel : PageModel
{
    private readonly UserApiClient _users;

    public IndexModel(UserApiClient users)
    {
        _users = users;
    }

    public class CreateInput
    {
        [Required(ErrorMessage = "Skriv navn.")]
        [StringLength(100)]
        public string FullName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Skriv email.")]
        [EmailAddress(ErrorMessage = "Ugyldig email.")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "Vælg et kodeord.")]
        [MinLength(6, ErrorMessage = "Kodeordet skal være mindst 6 tegn.")]
        public string Password { get; set; } = string.Empty;

        [Required(ErrorMessage = "Skriv arbejdssted.")]
        public string AssignedLocation { get; set; } = "København";
    }

    public class EditInput
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Skriv navn.")]
        [StringLength(100)]
        public string FullName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Skriv email.")]
        [EmailAddress(ErrorMessage = "Ugyldig email.")]
        public string Email { get; set; } = string.Empty;

        // Valgfrit: tomt = behold det nuværende kodeord.
        [MinLength(6, ErrorMessage = "Kodeordet skal være mindst 6 tegn.")]
        public string? Password { get; set; }

        [Required(ErrorMessage = "Skriv arbejdssted.")]
        public string AssignedLocation { get; set; } = "København";
    }

    // Formularerne i boksene. Udfyldes igen, hvis serveren afviser dem (fx email i brug).
    public CreateInput Create { get; set; } = new();
    public EditInput Edit { get; set; } = new();

    // "create" eller "edit": hvilken boks der skal åbnes igen, fordi formularen havde fejl.
    public string? OpenDialog { get; private set; }
    public string? DialogError { get; private set; }

    public List<EmployeeInfo> Employees { get; private set; } = new();
    public string? Error { get; private set; }

    public async Task OnGetAsync(CancellationToken ct) => await LoadAsync(ct);

    // [Bind(Prefix)] binder kun felterne fra netop denne formular, så den anden formulars
    // valideringsregler ikke giver fejl.
    public async Task<IActionResult> OnPostCreateAsync([Bind(Prefix = nameof(Create))] CreateInput input, CancellationToken ct)
    {
        Create = input;
        if (!ModelState.IsValid)
            return await ReopenAsync("create", null, ct);

        var result = await _users.CreateEmployeeAsync(input.FullName.Trim(), input.Email.Trim(), input.Password,
            input.AssignedLocation.Trim(), ct);
        if (!result.Ok)
            return await ReopenAsync("create", Translate(result.Error), ct);

        TempData["Toast"] = $"{result.Value!.FullName} er oprettet som medarbejder og kan nu logge ind.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostEditAsync([Bind(Prefix = nameof(Edit))] EditInput input, CancellationToken ct)
    {
        Edit = input;
        if (!ModelState.IsValid)
            return await ReopenAsync("edit", null, ct);

        var result = await _users.UpdateEmployeeAsync(input.Id, input.FullName.Trim(), input.Email.Trim(),
            input.AssignedLocation.Trim(), input.Password, ct);
        if (!result.Ok)
            return await ReopenAsync("edit", Translate(result.Error), ct);

        TempData["Toast"] = $"{result.Value!.FullName} er opdateret.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id, string? name, CancellationToken ct)
    {
        var result = await _users.DeleteEmployeeAsync(id, ct);
        TempData["Toast"] = result.Ok ? $"{name ?? "Medarbejderen"} er slettet." : null;
        if (!result.Ok)
        {
            Error = result.Error;
            await LoadAsync(ct);
            return Page();
        }
        return RedirectToPage();
    }

    private async Task<IActionResult> ReopenAsync(string dialog, string? error, CancellationToken ct)
    {
        OpenDialog = dialog;
        DialogError = error;
        await LoadAsync(ct);
        return Page();
    }

    private static string? Translate(string? error) => error == "A user with this email already exists."
        ? "Der findes allerede en bruger med den email."
        : error;

    private async Task LoadAsync(CancellationToken ct)
    {
        var result = await _users.GetEmployeesAsync(ct);
        Employees = result.Value ?? new();
        Error ??= result.Error;
    }
}
