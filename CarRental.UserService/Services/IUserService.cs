using CarRental.Shared.DTOs;
using CarRental.UserService.Auth;
using CarRental.UserService.Models;

namespace CarRental.UserService.Services;

public enum EmployeeChange { Ok, NotFound, EmailTaken }

public interface IUserService
{
    Task<Customer?> RegisterCustomerAsync(Customer customer, string plainTextPassword);
    Task<User?> LoginAsync(string email, string plainTextPassword);

    // Krav: Google-login. Finder brugeren på email, eller opretter en ny kunde.
    Task<User> GetOrCreateGoogleUserAsync(GoogleUserInfo googleUser);

    Task<User?> GetUserByIdAsync(int userId);
    Task<Customer?> GetCustomerByIdAsync(int customerId);
    Task<List<Customer>> GetAllCustomersAsync();

    // Krav: kunden kan udfylde/rette sin profil (fødselsdato og kørekort).
    // null = kunden findes ikke. Valider først med UserValidation.ValidateProfile.
    Task<Customer?> UpdateCustomerProfileAsync(int customerId, UpdateProfileRequest request);

    // Krav: admin opretter medarbejdere. Rollen er altid Employee – en admin kan ikke oprettes her.
    // Returnerer null, hvis emailen allerede er i brug.
    Task<Employee?> CreateEmployeeAsync(string fullName, string email, string plainTextPassword, string assignedLocation);
    Task<List<Employee>> GetAllEmployeesAsync();

    // Ret en medarbejder. newPassword = null beholder det nuværende kodeord.
    Task<(EmployeeChange Result, Employee? Employee)> UpdateEmployeeAsync(int employeeId, string fullName, string email,
        string assignedLocation, string? newPassword);

    // Slet en medarbejder. Virker kun på medarbejdere – aldrig på admin eller kunder.
    Task<bool> DeleteEmployeeAsync(int employeeId);

    // Krav: 21+ og gyldigt kørekort — kaldes af Booking Service før en booking oprettes.
    // validUntil = lejeperiodens slutdato: kørekortet skal gælde, indtil bilen afleveres.
    Task<CustomerEligibilityDto> CheckEligibilityAsync(int customerId, DateTime? validUntil = null);
}
