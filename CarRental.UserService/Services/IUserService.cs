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

    // Krav: 21+ og gyldigt kørekort — kaldes af Booking Service før en booking oprettes.
    Task<CustomerEligibilityDto> CheckEligibilityAsync(int customerId);
}
