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
}
