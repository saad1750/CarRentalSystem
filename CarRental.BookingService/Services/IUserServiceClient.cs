using CarRental.Shared.DTOs;

namespace CarRental.BookingService.Services;

public interface IUserServiceClient
{
    // Krav: 21+ og gyldigt kørekort – hele lejeperioden (validUntil = slutdato).
    Task<CustomerEligibilityDto?> CheckEligibilityAsync(int customerId, DateTime validUntil);
}
