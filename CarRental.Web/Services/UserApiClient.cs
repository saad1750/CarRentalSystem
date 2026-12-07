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

    // Kun admin: medarbejdere (User Service sætter selv rollen til Employee).
    public Task<ApiResult<List<EmployeeInfo>>> GetEmployeesAsync(CancellationToken ct = default) =>
        SendAsync<List<EmployeeInfo>>(() => Http.GetAsync("api/v1/users/employees", ct), ct);

    public Task<ApiResult<EmployeeInfo>> CreateEmployeeAsync(string fullName, string email, string password,
        string assignedLocation, CancellationToken ct = default) =>
        SendAsync<EmployeeInfo>(() => Http.PostAsJsonAsync("api/v1/users/employees",
            new { fullName, email, password, assignedLocation }, ct), ct);

    // password = null eller tomt beholder det nuværende kodeord.
    public Task<ApiResult<EmployeeInfo>> UpdateEmployeeAsync(int id, string fullName, string email,
        string assignedLocation, string? password, CancellationToken ct = default) =>
        SendAsync<EmployeeInfo>(() => Http.PutAsJsonAsync($"api/v1/users/employees/{id}",
            new { fullName, email, assignedLocation, password = string.IsNullOrEmpty(password) ? null : password }, ct), ct);

    public Task<ApiResult<bool>> DeleteEmployeeAsync(int id, CancellationToken ct = default) =>
        SendAsync<bool>(() => Http.DeleteAsync($"api/v1/users/employees/{id}", ct), ct);
}
