using System.Text.RegularExpressions;
using CarRental.UserService.Models;

namespace CarRental.UserService.Services;

// Inputtjek for registrering, profil og medarbejdere. Returnerer en fejltekst (vises i frontend)
// eller null, hvis alt er i orden. Tjekkes her på serveren, så man ikke kan snyde ved at kalde API'et direkte.
public static partial class UserValidation
{
    // Længde frem for krav om tal/specialtegn (som NIST SP 800-63B anbefaler),
    // plus afvisning af de mest almindelige kodeord.
    public const int MinPasswordLength = 8;

    // BCrypt bruger kun de første 72 bytes, så længere kodeord giver ingen ekstra sikkerhed.
    public const int MaxPasswordLength = 64;

    // De kodeord, angribere prøver først. Sammenlignes uden store/små bogstaver.
    private static readonly HashSet<string> CommonPasswords = new(StringComparer.OrdinalIgnoreCase)
    {
        "12345678", "123456789", "1234567890", "87654321", "11111111", "00000000", "12341234",
        "password", "password1", "password123", "passw0rd", "qwerty123", "qwertyuiop", "qwerty12",
        "abc12345", "abcd1234", "iloveyou", "welcome1", "letmein1", "sunshine", "princess",
        "football", "baseball", "dragon12", "monkey12", "admin123", "administrator", "test1234",
        "kodeord1", "kodeord123", "adgangskode", "hemmelig", "hemmelig1", "sommer2024", "sommer2025",
        "sommer2026", "vinter2026", "danmark1", "carrental", "carrental1", "bilutleje", "biludlejning"
    };

    public static string? ValidatePassword(string? password, string? email)
    {
        if (string.IsNullOrEmpty(password))
            return "Vælg et kodeord.";

        if (password.Length < MinPasswordLength)
            return $"Kodeordet skal være mindst {MinPasswordLength} tegn.";

        if (password.Length > MaxPasswordLength)
            return $"Kodeordet må højst være {MaxPasswordLength} tegn.";

        if (string.IsNullOrWhiteSpace(password))
            return "Kodeordet må ikke kun bestå af mellemrum.";

        if (password.Distinct().Count() == 1)
            return "Kodeordet må ikke bestå af det samme tegn igen og igen.";

        if (CommonPasswords.Contains(password))
            return "Kodeordet er for almindeligt. Vælg et andet.";

        var normalizedEmail = email?.Trim() ?? "";
        var localPart = normalizedEmail.Split('@')[0];
        if (normalizedEmail.Length > 0 && (password.Equals(normalizedEmail, StringComparison.OrdinalIgnoreCase)
                                           || (localPart.Length >= 4 && password.Contains(localPart, StringComparison.OrdinalIgnoreCase))))
            return "Kodeordet må ikke indeholde din email.";

        return null;
    }

    // Danske kørekort har et 8-cifret nummer (felt 5 på kortet). Vi accepterer "12345678",
    // "DK12345678", "DK 12345678" og "DK-12345678" og gemmer altid "DK-12345678".
    [GeneratedRegex(@"^(?:DK[\s-]?)?(\d{8})$", RegexOptions.IgnoreCase)]
    private static partial Regex DanishLicence();

    // Returnerer nummeret på standardformen, eller null hvis det ikke er et gyldigt dansk kørekortnummer.
    public static string? NormalizeLicenceNumber(string? licenceNumber)
    {
        if (string.IsNullOrWhiteSpace(licenceNumber))
            return null;

        var match = DanishLicence().Match(licenceNumber.Trim());
        return match.Success ? $"DK-{match.Groups[1].Value}" : null;
    }

    public const string LicenceFormatError = "Kørekortnummeret skal være 8 cifre, fx 12345678 eller DK-12345678.";

    // Fælles for registrering og profil: navn, fødselsdato og kørekort.
    private static string? ValidatePersonalDetails(string? fullName, DateTime dateOfBirth,
        string? licenceNumber, DateTime licenceExpiry, DateTime today)
    {
        if (fullName is { Length: > 200 })
            return "Navnet er for langt.";

        if (dateOfBirth.Year < 1900 || dateOfBirth.Date > today.Date)
            return "Ugyldig fødselsdato.";

        if (string.IsNullOrWhiteSpace(licenceNumber))
            return "Kørekortnummer mangler.";

        if (NormalizeLicenceNumber(licenceNumber) is null)
            return LicenceFormatError;

        if (licenceExpiry.Date <= dateOfBirth.Date)
            return "Kørekortets udløbsdato skal ligge efter fødselsdatoen.";

        return null;
    }

    public static string? ValidateProfile(UpdateProfileRequest request, DateTime today) =>
        ValidatePersonalDetails(request.FullName, request.DateOfBirth, request.DriversLicenceNumber,
            request.DriversLicenceExpiry, today);

    public static string? ValidateRegistration(string? fullName, string? email, string? password,
        DateTime dateOfBirth, string? licenceNumber, DateTime licenceExpiry, DateTime today)
    {
        if (string.IsNullOrWhiteSpace(fullName))
            return "Skriv dit navn.";

        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@') || email.Trim().Length > 200)
            return "Ugyldig email.";

        return ValidatePassword(password, email)
               ?? ValidatePersonalDetails(fullName, dateOfBirth, licenceNumber, licenceExpiry, today);
    }
}
