using CarRental.Shared.DTOs;

namespace CarRental.BookingService.Services;

public interface IUserServiceClient
{
    // Krav: 21+ og gyldigt kørekort – hele lejeperioden (validUntil = slutdato).
    Task<CustomerEligibilityDto?> CheckEligibilityAsync(int customerId, DateTime validUntil);

    // Kundens navn og e-mail til bekræftelsen. null hvis User Service ikke svarer.
    Task<CustomerContact?> GetCustomerAsync(int customerId);
}

// Svar fra User Service' GET /api/v1/users/{id}/contact (kun rollen "Service").
public record CustomerContact(int Id, string FullName, string Email);

