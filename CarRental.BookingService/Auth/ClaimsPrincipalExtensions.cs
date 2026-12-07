using System.Security.Claims;
using CarRental.Shared.Enums;
using Microsoft.IdentityModel.JsonWebTokens;

namespace CarRental.BookingService.Auth;

public static class ClaimsPrincipalExtensions
{
    // En kunde (sub-claim i JWT) må kun handle på egne vegne; Admin/Employee må alle.
    public static bool IsSelfOrStaff(this ClaimsPrincipal user, int customerId) =>
        user.IsStaff() || user.FindFirst(JwtRegisteredClaimNames.Sub)?.Value == customerId.ToString();

    public static bool IsStaff(this ClaimsPrincipal user) =>
        user.IsInRole(nameof(UserRole.Admin)) || user.IsInRole(nameof(UserRole.Employee));
}
