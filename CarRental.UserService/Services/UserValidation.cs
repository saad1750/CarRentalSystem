using CarRental.Shared.Enums;
using CarRental.UserService.Models;

namespace CarRental.UserService.Services;

// Inputtjek for de nye endpoints. Returnerer en fejltekst (vises i frontend) eller null hvis alt er i orden.
public static class UserValidation
{
    public const int MinPasswordLength = 6;

    public static string? ValidateProfile(UpdateProfileRequest request, DateTime today)
    {
        if (request.DateOfBirth.Year < 1900 || request.DateOfBirth.Date > today.Date)
            return "Ugyldig fødselsdato.";

        if (string.IsNullOrWhiteSpace(request.DriversLicenceNumber))
            return "Kørekortnummer mangler.";

        if (request.DriversLicenceNumber.Trim().Length > 50)
            return "Kørekortnummeret er for langt.";

        if (request.DriversLicenceExpiry.Date <= request.DateOfBirth.Date)
            return "Kørekortets udløbsdato skal ligge efter fødselsdatoen.";

        if (request.FullName is { Length: > 200 })
            return "Navnet er for langt.";

        return null;
    }

    public static string? ValidateStaff(CreateStaffRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.FullName) || request.FullName.Trim().Length > 200)
            return "Skriv et navn (højst 200 tegn).";

        var email = request.Email?.Trim() ?? string.Empty;
        if (email.Length is < 3 or > 320 || !email.Contains('@'))
            return "Ugyldig email.";

        if (string.IsNullOrEmpty(request.Password) || request.Password.Length < MinPasswordLength)
            return $"Kodeordet skal være mindst {MinPasswordLength} tegn.";

        var role = request.Role?.Trim() ?? string.Empty;
        var isAdmin = role.Equals(nameof(UserRole.Admin), StringComparison.OrdinalIgnoreCase);
        var isEmployee = role.Equals(nameof(UserRole.Employee), StringComparison.OrdinalIgnoreCase);
        if (!isAdmin && !isEmployee)
            return "Rollen skal være Admin eller Employee.";

        if (request.AssignedLocation is { Length: > 100 })
            return "Lokationen er for lang.";

        return null;
    }
}
