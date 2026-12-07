using System.ComponentModel.DataAnnotations;
using CarRental.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CarRental.Web.Pages.Admin.Users;

// Krav: kun admin kan oprette admins og medarbejdere (POST /api/v1/users/staff).
// Kunder opretter sig selv via "Opret konto".
[Authorize(Roles = "Admin")]
public class IndexModel : PageModel
{
    private readonly UserApiClient _users;

    public IndexModel(UserApiClient users)
    {
        _users = users;
    }

    public class StaffInput
    {
        [Required(ErrorMessage = "Skriv et navn.")]
        [StringLength(200)]
        public string FullName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Skriv en email.")]
        [EmailAddress(ErrorMessage = "Ugyldig email.")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "Vælg et kodeord.")]
        [MinLength(6, ErrorMessage = "Kodeordet skal være mindst 6 tegn.")]
        public string Password { get; set; } = string.Empty;

        [Required]
        public string Role { get; set; } = "Employee";

        [StringLength(100)]
        public string? AssignedLocation { get; set; }
    }

    [BindProperty]
    public StaffInput Input { get; set; } = new();

    public List<StaffInfo> Staff { get; private set; } = new();
    public string? Error { get; private set; }
    public string? CreateError { get; private set; }

    [TempData] public string? Message { get; set; }

    public async Task OnGetAsync(CancellationToken ct) => await LoadAsync(ct);

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            await LoadAsync(ct);
            return Page();
        }

        var result = await _users.CreateStaffAsync(new
        {
            fullName = Input.FullName,
            email = Input.Email,
            password = Input.Password,
            role = Input.Role,
            assignedLocation = Input.Role == "Employee" ? Input.AssignedLocation : null
        }, ct);

        if (result.Value is not { } created)
        {
            CreateError = result.Error;
            await LoadAsync(ct);
            return Page();
        }

        Message = $"{created.FullName} er oprettet som {(created.Role == "Admin" ? "admin" : "medarbejder")}. De kan nu logge ind med {created.Email}.";
        return RedirectToPage();
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        var result = await _users.GetAllStaffAsync(ct);
        Staff = result.Value ?? new();
        Error = result.Error;
    }
}
