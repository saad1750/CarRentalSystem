using System.ComponentModel.DataAnnotations;
using CarRental.Shared.Enums;
using CarRental.UserService.Models;
using CarRental.UserService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.JsonWebTokens;

namespace CarRental.UserService.Controllers;

[ApiController]
[Route("api/v1/users")]
[Route("api/user")] // forældet (deprecated) – brug /api/v1/users
[Authorize] // alle endpoints kræver login, medmindre andet er angivet
public class UserController : ControllerBase
{
    private const string StaffRoles = nameof(UserRole.Admin) + "," + nameof(UserRole.Employee);
    private const string AdminRole = nameof(UserRole.Admin);

    private readonly IUserService _userService;

    // Sat op via DI i Program.cs.
    public UserController(IUserService userService)
    {
        _userService = userService;
    }

    // Krav: admin/medarbejder kan se alle kunder.
    [HttpGet]
    [Authorize(Roles = StaffRoles)]
    public async Task<IActionResult> GetAllCustomers()
    {
        var customers = await _userService.GetAllCustomersAsync();
        return Ok(customers.Select(CustomerDto.From));
    }

    // Profilopslag. En kunde må kun se sig selv; Admin/Employee må se alle.
    [HttpGet("{customerId:int}")]
    public async Task<IActionResult> GetCustomer(int customerId)
    {
        if (!IsSelfOrStaff(customerId))
            return Forbid();

        var customer = await _userService.GetCustomerByIdAsync(customerId);
        return customer is null ? NotFound() : Ok(CustomerDto.From(customer));
    }

    // Krav: kunden udfylder sin profil (fødselsdato og kørekort). Nødvendigt for Google-kunder,
    // som oprettes uden – ellers afviser 21+/kørekort-tjekket deres bookinger.
    // En kunde må kun rette sig selv; Admin/Employee må rette alle kunder.
    [HttpPut("{customerId:int}/profile")]
    public async Task<IActionResult> UpdateProfile(int customerId, UpdateProfileRequest request)
    {
        if (!IsSelfOrStaff(customerId))
            return Forbid();

        var error = UserValidation.ValidateProfile(request, DateTime.UtcNow);
        if (error is not null)
            return BadRequest(error);

        // Kørekortnummeret gemmes altid som "DK-12345678".
        request = request with { DriversLicenceNumber = UserValidation.NormalizeLicenceNumber(request.DriversLicenceNumber)! };
        var customer = await _userService.UpdateCustomerProfileAsync(customerId, request);
        return customer is null ? NotFound() : Ok(CustomerDto.From(customer));
    }


    // ---------- Medarbejdere (kun admin) ----------
    // Admin findes fra start (testdata) og kan ikke oprettes via API'et. Admin kan oprette
    // medarbejdere; rollen sættes her på serveren og kan ikke vælges af klienten.

    public record CreateEmployeeRequest(
        [Required, StringLength(100)] string FullName,
        [Required, EmailAddress] string Email,
        [Required] string Password,
        [StringLength(100)] string? AssignedLocation);

    [HttpGet("employees")]
    [Authorize(Roles = AdminRole)]
    public async Task<IActionResult> GetEmployees()
    {
        var employees = await _userService.GetAllEmployeesAsync();
        return Ok(employees.Select(EmployeeDto.From));
    }

    [HttpPost("employees")]
    [Authorize(Roles = AdminRole)]
    public async Task<IActionResult> CreateEmployee(CreateEmployeeRequest request)
    {
        // Samme kodeordskrav som for kunder (se UserValidation).
        if (UserValidation.ValidatePassword(request.Password, request.Email) is { } passwordError)
            return BadRequest(passwordError);

        var employee = await _userService.CreateEmployeeAsync(
            request.FullName, request.Email, request.Password, request.AssignedLocation ?? "København");

        if (employee is null)
            return Conflict("A user with this email already exists.");

        return StatusCode(StatusCodes.Status201Created, EmployeeDto.From(employee));
    }

    // Password er valgfrit ved rettelse: tomt = behold det nuværende kodeord.
    public record UpdateEmployeeRequest(
        [Required, StringLength(100)] string FullName,
        [Required, EmailAddress] string Email,
        [StringLength(100)] string? AssignedLocation,
        string? Password);

    [HttpPut("employees/{employeeId:int}")]
    [Authorize(Roles = AdminRole)]
    public async Task<IActionResult> UpdateEmployee(int employeeId, UpdateEmployeeRequest request)
    {
        if (!string.IsNullOrEmpty(request.Password)
            && UserValidation.ValidatePassword(request.Password, request.Email) is { } passwordError)
            return BadRequest(passwordError);

        var (result, employee) = await _userService.UpdateEmployeeAsync(employeeId, request.FullName, request.Email,
            request.AssignedLocation ?? "København", request.Password);

        return result switch
        {
            EmployeeChange.NotFound => NotFound("Employee not found."),
            EmployeeChange.EmailTaken => Conflict("A user with this email already exists."),
            _ => Ok(EmployeeDto.From(employee!))
        };
    }

    // Sletter medarbejderen. Et token, der allerede er udstedt, virker til det udløber (JWT er stateless).
    [HttpDelete("employees/{employeeId:int}")]
    [Authorize(Roles = AdminRole)]
    public async Task<IActionResult> DeleteEmployee(int employeeId)
    {
        return await _userService.DeleteEmployeeAsync(employeeId) ? NoContent() : NotFound("Employee not found.");
    }

    // Krav: 21+ og gyldigt kørekort — kaldes af Booking Service (service-til-service,
    // uden brugerens token). Derfor åben her; API Gateway eksponerer ikke denne rute udadtil.
    // validUntil (valgfri) = lejeperiodens slutdato: kørekortet skal gælde, indtil bilen afleveres.
    [HttpGet("{customerId:int}/eligibility")]
    [AllowAnonymous]
    public async Task<IActionResult> CheckEligibility(int customerId, [FromQuery] DateTime? validUntil = null)
    {
        var result = await _userService.CheckEligibilityAsync(customerId, validUntil);
        return Ok(result);
    }

    // Kundens navn og e-mail til bekræftelses-mailen. Kaldes af Booking Service med en service-token
    // (rollen "Service"), fordi der ikke er en bruger, når betalingen bekræftes. Personoplysninger,
    // så endpointet er ikke åbent som eligibility. API Gateway eksponerer det heller ikke udadtil.
    public record CustomerContactResponse(int Id, string FullName, string Email);

    [HttpGet("{customerId:int}/contact")]
    [Authorize(Roles = "Service")]
    public async Task<IActionResult> GetContact(int customerId)
    {
        var customer = await _userService.GetCustomerByIdAsync(customerId);
        return customer is null
            ? NotFound()
            : Ok(new CustomerContactResponse(customer.Id, customer.FullName, customer.Email));
    }

    private bool IsSelfOrStaff(int customerId)
    {
        var isStaff = User.IsInRole(nameof(UserRole.Admin)) || User.IsInRole(nameof(UserRole.Employee));
        var isSelf = User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value == customerId.ToString();
        return isStaff || isSelf;
    }
}
