using CarRental.PaymentService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CarRental.PaymentService.Controllers;

// Versionering: /api/v1/payments er den officielle route.
// /api/payment beholdes midlertidigt, så eksisterende klienter ikke går i stykker.
// Kun for indloggede brugere: kræver et gyldigt JWT (Authorization: Bearer <token>).
// Uden token svarer servicen 401 Unauthorized.
[Authorize]
[ApiController]
[Route("api/v1/payments")]
[Route("api/payment")] // deprecated
public class PaymentController : ControllerBase
{
    private readonly IPaymentService _paymentService;

    public PaymentController(IPaymentService paymentService)
    {
        _paymentService = paymentService;
    }

    public record ProcessPaymentRequest(int BookingId, decimal Amount);

    // Krav: betaling online.
    // Idempotency-Key (header, valgfri): klienten sender et unikt id pr. betalingsforsøg,
    // fx en GUID. Sendes samme request igen, returneres den samme betaling.
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> ProcessPayment(
        ProcessPaymentRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey)
    {
        if (request.Amount <= 0)
            return BadRequest("Amount must be greater than 0.");

        if (idempotencyKey is { Length: > 100 })
            return BadRequest("Idempotency-Key must be at most 100 characters.");

        try
        {
            var payment = await _paymentService.ProcessPaymentAsync(request.BookingId, request.Amount, idempotencyKey);
            return Ok(payment);
        }
        catch (IdempotencyKeyConflictException ex)
        {
            // Samme nøgle med en anden booking eller et andet beløb.
            return UnprocessableEntity(ex.Message);
        }
    }

    [HttpGet("booking/{bookingId:int}")]
    public async Task<IActionResult> GetByBooking(int bookingId)
    {
        var payment = await _paymentService.GetByBookingIdAsync(bookingId);
        return payment is null ? NotFound() : Ok(payment);
    }
}
