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
        var isStaff = User.IsInRole(nameof(UserRole.Admin)) || User.IsInRole(nameof(UserRole.Employee));
        var isSelf = User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value == customerId.ToString();

        if (!isStaff && !isSelf)
            return Forbid();

        var customer = await _userService.GetCustomerByIdAsync(customerId);
        return customer is null ? NotFound() : Ok(CustomerDto.From(customer));
    }

    // Krav: 21+ og gyldigt kørekort — kaldes af Booking Service (service-til-service,
    // uden brugerens token). Derfor åben her; API Gateway eksponerer ikke denne rute udadtil.
    [HttpGet("{customerId:int}/eligibility")]
    [AllowAnonymous]
    public async Task<IActionResult> CheckEligibility(int customerId)
    {
        var result = await _userService.CheckEligibilityAsync(customerId);
        return Ok(result);
    }
}
