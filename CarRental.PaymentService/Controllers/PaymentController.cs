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
    private readonly IBookingClient _bookings;

    public PaymentController(IPaymentService paymentService, IBookingClient bookings)
    {
        _paymentService = paymentService;
        _bookings = bookings;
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

        // Security: beløbet fra klienten kan ikke stoles på. Booking Service bekræfter, at
        // bookingen er kundens egen (JWT "sub"), og at beløbet er bookingens pris.
        var customerId = User.FindFirst("sub")?.Value;
        if (string.IsNullOrEmpty(customerId))
            return Forbid();

        var check = await _bookings.CheckAsync(request.BookingId, request.Amount, customerId,
            Request.Headers.Authorization.ToString(), HttpContext.RequestAborted);
        switch (check)
        {
            case BookingCheck.NotFound:
                return NotFound("Booking not found for this customer.");
            case BookingCheck.WrongAmount:
                return BadRequest("Amount does not match the booking price.");
            case BookingCheck.Unavailable:
                return StatusCode(StatusCodes.Status503ServiceUnavailable, "Booking Service is unavailable. Try again.");
        }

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

    // Krav (admin): "View payment statuses related to reservations".
    // Personalets overblik henter betalingsstatus for en hel side bookinger på én gang:
    // GET /api/v1/payments?bookingId=1&bookingId=2 ... (højst 100).
    [HttpGet]
    [Authorize(Roles = "Admin,Employee")]
    public async Task<IActionResult> GetByBookings([FromQuery] int[] bookingId)
    {
        if (bookingId.Length > 100)
            return BadRequest("At most 100 booking ids per request.");

        return Ok(await _paymentService.GetLatestByBookingIdsAsync(bookingId));
    }

    // Security: en kunde må kun se betalingen for sine egne bookinger. Personalet må se alle.
    // Ejerskabet tjekkes hos Booking Service, ligesom ved betaling. En andens booking giver 404,
    // så man ikke kan gætte sig til, hvilke booking-numre der findes.
    [HttpGet("booking/{bookingId:int}")]
    public async Task<IActionResult> GetByBooking(int bookingId)
    {
        if (!User.IsInRole("Admin") && !User.IsInRole("Employee"))
        {
            var customerId = User.FindFirst("sub")?.Value;
            if (string.IsNullOrEmpty(customerId))
                return Forbid();

            var check = await _bookings.CheckOwnerAsync(bookingId, customerId,
                Request.Headers.Authorization.ToString(), HttpContext.RequestAborted);
            if (check == BookingCheck.NotFound)
                return NotFound();
            if (check == BookingCheck.Unavailable)
                return StatusCode(StatusCodes.Status503ServiceUnavailable, "Booking Service is unavailable. Try again.");
        }

        var payment = await _paymentService.GetByBookingIdAsync(bookingId);
        return payment is null ? NotFound() : Ok(payment);
    }
}

