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

// Medarbejder set udefra (admin-siden). Uden kodeord.
public record EmployeeDto(int Id, string FullName, string Email, string AssignedLocation, DateTime CreatedAt)
{
    public static EmployeeDto From(Employee e) => new(e.Id, e.FullName, e.Email, e.AssignedLocation, e.CreatedAt);
}

public record LoginResponse(string Token, DateTime ExpiresAt, UserDto User);
