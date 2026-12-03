using CarRental.PaymentService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CarRental.PaymentService.Controllers;

// Versionering: /api/v1/payments er den officielle route.
// /api/payment beholdes midlertidigt, så eksisterende kald ikke går i stykker.
// Kræver gyldig JWT (401 uden token, 401 ved ugyldigt/udløbet token).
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
    // Idempotency-Key (header): klienten sender et unikt id pr. betalingsforsøg, fx en GUID.
    // Sendes samme request igen (dobbeltklik, retry efter timeout), returneres den samme betaling.
    [HttpPost]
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

