using System.Security.Claims;
using CarRental.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CarRental.Web.Pages.Account;

// Min profil. Kunder ser også alder, kørekort og om de må leje (User Service).
[Authorize]
public class ProfileModel : PageModel
{
    private readonly UserApiClient _users;

    public ProfileModel(UserApiClient users)
    {
        _users = users;
    }

    public CustomerInfo? Customer { get; private set; }
    public string? Role { get; private set; }
    public string? Error { get; private set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        Role = User.FindFirstValue(ClaimTypes.Role);
        if (Role != "Customer" || !int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
            return;

        var result = await _users.GetCustomerAsync(id, ct);
        Customer = result.Value;
        Error = result.Error;
    }
}
