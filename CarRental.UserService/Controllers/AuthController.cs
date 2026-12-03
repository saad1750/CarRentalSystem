using CarRental.UserService.Auth;
using CarRental.UserService.Models;
using CarRental.UserService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.JsonWebTokens;

namespace CarRental.UserService.Controllers;

// Krav: registrering og login (kunde/admin/medarbejder-roller) + Google-login.
[ApiController]
[Route("api/v1/auth")]
[Route("api/auth")] // forældet (deprecated) – brug /api/v1/auth
public class AuthController : ControllerBase
{
    private readonly IUserService _userService;
    private readonly ITokenService _tokenService;
    private readonly IGoogleTokenValidator _googleValidator;

    // Sat op via DI i Program.cs.
    public AuthController(IUserService userService, ITokenService tokenService, IGoogleTokenValidator googleValidator)
    {
        _userService = userService;
        _tokenService = tokenService;
        _googleValidator = googleValidator;
    }

    // Det frontend sender ved registrering — de sidste tre felter bruges
    // til alder/kørekort-tjek.
    public record RegisterCustomerRequest(
        string FullName,
        string Email,
        string Password,
        DateTime DateOfBirth,
        string DriversLicenceNumber,
        DateTime DriversLicenceExpiry);

    [HttpPost("register")]
    [AllowAnonymous]
    public async Task<IActionResult> Register(RegisterCustomerRequest request)
    {
        var customer = new Customer
        {
            FullName = request.FullName,
            Email = request.Email,
            DateOfBirth = request.DateOfBirth,
            DriversLicenceNumber = request.DriversLicenceNumber,
            DriversLicenceExpiry = request.DriversLicenceExpiry
        };

        var result = await _userService.RegisterCustomerAsync(customer, request.Password);

        if (result is null)
            return Conflict("A user with this email already exists.");

        // Kunden logges ind med det samme – frontend får en token tilbage.
        return StatusCode(StatusCodes.Status201Created, CreateLoginResponse(result));
    }

    public record LoginRequest(string Email, string Password);

    // Krav: login. Returnerer en JWT med brugerens rolle (Customer/Admin/Employee).
    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<ActionResult<LoginResponse>> Login(LoginRequest request)
    {
        var user = await _userService.LoginAsync(request.Email, request.Password);

        if (user is null)
            return Unauthorized("Invalid email or password.");

        return Ok(CreateLoginResponse(user));
    }

    public record GoogleLoginRequest(string IdToken);

    // Krav: Google-login via OpenID Connect. Frontend sender Googles ID-token,
    // vi validerer det og udsteder vores egen JWT – resten af systemet ser kun vores token.
    [HttpPost("google")]
    [AllowAnonymous]
    public async Task<ActionResult<LoginResponse>> GoogleLogin(GoogleLoginRequest request)
    {
        var googleUser = await _googleValidator.ValidateAsync(request.IdToken);

        if (googleUser is null)
            return Unauthorized("Invalid Google token.");

        var user = await _userService.GetOrCreateGoogleUserAsync(googleUser);
        return Ok(CreateLoginResponse(user));
    }

    // Hvem er jeg? Kræver en gyldig JWT i Authorization-headeren.
    [HttpGet("me")]
    [Authorize]
    public async Task<ActionResult<UserDto>> Me()
    {
        if (!int.TryParse(User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var userId))
            return Unauthorized();

        var user = await _userService.GetUserByIdAsync(userId);
        return user is null ? NotFound() : Ok(UserDto.From(user));
    }

    private LoginResponse CreateLoginResponse(User user)
    {
        var token = _tokenService.CreateToken(user);
        return new LoginResponse(token.Token, token.ExpiresAt, UserDto.From(user));
    }
}
