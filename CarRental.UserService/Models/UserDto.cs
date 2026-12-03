namespace CarRental.UserService.Models;

// Det API'et sender ud om en bruger. Entiteterne returneres aldrig direkte,
// så PasswordHash aldrig ender i et HTTP-svar.
public record UserDto(int Id, string FullName, string Email, string Role)
{
    public static UserDto From(User user) => new(user.Id, user.FullName, user.Email, user.Role.ToString());
}

public record CustomerDto(
    int Id,
    string FullName,
    string Email,
    DateTime DateOfBirth,
    string DriversLicenceNumber,
    DateTime DriversLicenceExpiry,
    int Age,
    bool IsEligibleToRent)
{
    public static CustomerDto From(Customer c) => new(
        c.Id, c.FullName, c.Email, c.DateOfBirth, c.DriversLicenceNumber,
        c.DriversLicenceExpiry, c.Age, c.IsEligibleToRent);
}

public record LoginResponse(string Token, DateTime ExpiresAt, UserDto User);
