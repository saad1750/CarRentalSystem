using System.Security.Claims;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CarRental.Web.Pages;

public class IndexModel : PageModel
{
    public string? Role { get; private set; }

    public void OnGet()
    {
        Role = User.FindFirst(ClaimTypes.Role)?.Value;
    }
}
