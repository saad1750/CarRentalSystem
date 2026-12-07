using CarRental.Shared.Enums;
using CarRental.UserService.Models;

namespace CarRental.UserService.Services;

// Inputtjek for profil-endpointet. Returnerer en fejltekst (vises i frontend) eller null hvis alt er i orden.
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
}
