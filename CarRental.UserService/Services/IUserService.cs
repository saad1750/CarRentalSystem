using CarRental.Shared.DTOs;
using CarRental.UserService.Auth;
using CarRental.UserService.Models;

namespace CarRental.UserService.Services;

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

    // Krav: admin opretter admin/medarbejder. null = email allerede i brug.
    // Valider først med UserValidation.ValidateStaff.
    Task<User?> CreateStaffAsync(CreateStaffRequest request);
    Task<List<User>> GetAllStaffAsync();

    // Krav: 21+ og gyldigt kørekort — kaldes af Booking Service før en booking oprettes.
    Task<CustomerEligibilityDto> CheckEligibilityAsync(int customerId);
}
