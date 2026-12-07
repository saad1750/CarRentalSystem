namespace CarRental.UserService.Models;

// Det API'et sender ud om en bruger. Entiteterne returneres aldrig direkte,
// så PasswordHash aldrig ender i et HTTP-svar.
// ProfileComplete er false for kunder, der mangler fødselsdato/kørekort (fx nye Google-kunder).
public record UserDto(int Id, string FullName, string Email, string Role, bool ProfileComplete)
{
    public static UserDto From(User user) => new(
        user.Id, user.FullName, user.Email, user.Role.ToString(),
        user is not Customer c || c.IsProfileComplete);
}

public record CustomerDto(
    int Id,
    string FullName,
    string Email,
    DateTime DateOfBirth,
    string DriversLicenceNumber,
    DateTime DriversLicenceExpiry,
    int Age,
    bool IsEligibleToRent,
    bool ProfileComplete)
{
    public static CustomerDto From(Customer c) => new(
        c.Id, c.FullName, c.Email, c.DateOfBirth, c.DriversLicenceNumber,
        c.DriversLicenceExpiry, c.Age, c.IsEligibleToRent, c.IsProfileComplete);
}

// Admin og medarbejdere (GET/POST /api/v1/users/staff).
public record StaffDto(int Id, string FullName, string Email, string Role, string? AssignedLocation)
{
    public static StaffDto From(User user) => new(
        user.Id, user.FullName, user.Email, user.Role.ToString(),
        (user as Employee)?.AssignedLocation);
}

public record LoginResponse(string Token, DateTime ExpiresAt, UserDto User);

// PUT /api/v1/users/{id}/profile – kunden udfylder eller retter sin profil.
public record UpdateProfileRequest(
    string? FullName,
    DateTime DateOfBirth,
    string DriversLicenceNumber,
    DateTime DriversLicenceExpiry);

// POST /api/v1/users/staff – admin opretter en ny admin eller medarbejder.
public record CreateStaffRequest(
    string FullName,
    string Email,
    string Password,
    string Role,
    string? AssignedLocation);
