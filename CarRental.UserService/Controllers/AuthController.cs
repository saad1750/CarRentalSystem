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
    private readonly ILoginThrottle _loginThrottle;

    // Sat op via DI i Program.cs.
    public AuthController(IUserService userService, ITokenService tokenService, IGoogleTokenValidator googleValidator,
        ILoginThrottle loginThrottle)
    {
        _userService = userService;
        _tokenService = tokenService;
        _googleValidator = googleValidator;
        _loginThrottle = loginThrottle;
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
        // Krav til kodeord og kørekortnummer tjekkes her, ikke kun i frontend (400 med dansk fejltekst).
        var error = UserValidation.ValidateRegistration(request.FullName, request.Email, request.Password,
            request.DateOfBirth, request.DriversLicenceNumber, request.DriversLicenceExpiry, DateTime.UtcNow);
        if (error is not null)
            return BadRequest(error);

        var customer = new Customer
        {
            FullName = request.FullName.Trim(),
            Email = request.Email,
            DateOfBirth = request.DateOfBirth,
            DriversLicenceNumber = UserValidation.NormalizeLicenceNumber(request.DriversLicenceNumber)!,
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
    // Efter 5 forkerte forsøg på samme email inden for 15 minutter svares 429 (se LoginThrottle).
    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<ActionResult<LoginResponse>> Login(LoginRequest request)
    {
        var email = request.Email ?? string.Empty;

        if (_loginThrottle.RetryAfter(email) is { } wait)
        {
            Response.Headers.RetryAfter = ((int)Math.Ceiling(wait.TotalSeconds)).ToString();
            return StatusCode(StatusCodes.Status429TooManyRequests, "Too many failed login attempts. Try again later.");
        }

        var user = await _userService.LoginAsync(email, request.Password ?? string.Empty);

        if (user is null)
        {
            _loginThrottle.RegisterFailure(email);
            return Unauthorized("Invalid email or password.");
        }

        _loginThrottle.Reset(email);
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
