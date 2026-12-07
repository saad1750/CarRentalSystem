using System.Net.Http.Json;

namespace CarRental.Web.Services;

// Taler med User Service gennem API Gateway (/api/v1/users). Alle kald kræver JWT.
public class UserApiClient : ApiClientBase
{
    public UserApiClient(HttpClient http) : base(http)
    {
    }

    // En kunde må kun se sig selv; personale må se alle.
    public Task<ApiResult<CustomerInfo>> GetCustomerAsync(int customerId, CancellationToken ct = default) =>
        SendAsync<CustomerInfo>(() => Http.GetAsync($"api/v1/users/{customerId}", ct), ct);

    // Kun personale (Admin/Employee).
    public Task<ApiResult<List<CustomerInfo>>> GetAllCustomersAsync(CancellationToken ct = default) =>
        SendAsync<List<CustomerInfo>>(() => Http.GetAsync("api/v1/users", ct), ct);

    // Udfyld/ret profil. Kunden selv, eller personale.
    public Task<ApiResult<CustomerInfo>> UpdateProfileAsync(int customerId, object request, CancellationToken ct = default) =>
        SendAsync<CustomerInfo>(() => Http.PutAsJsonAsync($"api/v1/users/{customerId}/profile", request, ct), ct);

    // Kun Admin.
    public Task<ApiResult<List<StaffInfo>>> GetAllStaffAsync(CancellationToken ct = default) =>
        SendAsync<List<StaffInfo>>(() => Http.GetAsync("api/v1/users/staff", ct), ct);

    // Kun Admin: opret ny admin eller medarbejder.
    public Task<ApiResult<StaffInfo>> CreateStaffAsync(object request, CancellationToken ct = default) =>
        SendAsync<StaffInfo>(() => Http.PostAsJsonAsync("api/v1/users/staff", request, ct), ct);
}
