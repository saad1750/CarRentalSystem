using CarRental.BookingService.Services;
using CarRental.Shared.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.JsonWebTokens;

namespace CarRental.BookingService.Controllers;

// Adgang (JWT fra User Service):
//  - alle endpoints kræver login
//  - en kunde må kun oprette og se bookinger for sig selv; Admin/Employee må alle
//  - afhentning, aflevering og manuel bekræftelse kræver Admin eller Employee
// Versionering: /api/v1/bookings er den officielle route. /api/booking beholdes som forældet.
[ApiController]
[Route("api/v1/bookings")]
[Route("api/booking")] // forældet (deprecated) – brug /api/v1/bookings
[Authorize]
public class BookingController : ControllerBase
{
    private const string StaffRoles = nameof(UserRole.Admin) + "," + nameof(UserRole.Employee);

    private readonly IBookingService _bookingService;

    // Sat op via DI i Program.cs.
    public BookingController(IBookingService bookingService)
    {
        _bookingService = bookingService;
    }

    public record CreateBookingRequest(int CustomerId, int CarId, DateTime StartDate, DateTime EndDate);

    // Krav: booking af bil for en valgt periode.
    // Idempotency-Key (valgfri header, fx et GUID pr. klik på "Book"): sendes samme
    // request igen med samme nøgle, returneres den samme booking i stedet for en ny.
    [HttpPost]
    public async Task<IActionResult> CreateBooking(
        CreateBookingRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey)
    {
        if (!IsSelfOrStaff(request.CustomerId))
            return Forbid();

        if (idempotencyKey is not null && (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > 100))
            return BadRequest("Idempotency-Key must be between 1 and 100 characters.");

        var result = await _bookingService.CreateBookingAsync(
            request.CustomerId, request.CarId, request.StartDate, request.EndDate, idempotencyKey);

        if (result.IsConflict)
            return Conflict(result.Error);

        if (result.IsReplay)
            Response.Headers["Idempotent-Replayed"] = "true";

        return result.Success ? Ok(result.Booking) : BadRequest(result.Error);
    }

    // Krav: annullering af booking. En kunde må kun annullere sine egne; Admin/Employee må alle.
    [HttpPost("{bookingId:int}/cancel")]
    public async Task<IActionResult> CancelBooking(int bookingId)
    {
        int? customerId = null;
        if (!IsStaff())
        {
            if (!int.TryParse(User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var id))
                return Forbid();
            customerId = id;
        }

        var result = await _bookingService.CancelBookingAsync(bookingId, customerId);
        if (result.IsForbidden)
            return Forbid();
        return result.Success ? Ok(result.Booking) : BadRequest(result.Error);
    }

    // Kaldes af Payment Service efter vellykket betaling.
    [HttpPost("{bookingId:int}/confirm")]
    [Authorize(Roles = StaffRoles)]
    public async Task<IActionResult> ConfirmBooking(int bookingId)
    {
        var result = await _bookingService.ConfirmBookingAsync(bookingId);
        return result.Success ? Ok(result.Booking) : BadRequest(result.Error);
    }

    // Krav: booking-historik.
    [HttpGet("history/{customerId:int}")]
    public async Task<IActionResult> GetHistory(int customerId)
    {
        if (!IsSelfOrStaff(customerId))
            return Forbid();

        var history = await _bookingService.GetBookingHistoryAsync(customerId);
        return Ok(history);
    }

    // Personalets overblik: alle bookinger, filtreret og side for side (paginering).
    // view: pickups | returns | active | overdue | all. date: dagen for pickups/returns (standard i dag, UTC).
    // customerId kan gentages (?customerId=2&customerId=5) – frontenden finder kunder på navn i User Service.
    [HttpGet]
    [Authorize(Roles = StaffRoles)]
    public async Task<IActionResult> GetBookings(
        [FromQuery] string? view, [FromQuery] string? search, [FromQuery] int[]? customerId,
        [FromQuery] DateTime? date, [FromQuery] int page = 1, [FromQuery] int pageSize = 20)
    {
        view = BookingViews.Names.Contains(view) ? view! : BookingViews.All;
        var now = DateTime.UtcNow;
        var day = DateTime.SpecifyKind((date ?? now).Date, DateTimeKind.Utc);

        var result = await _bookingService.SearchBookingsAsync(
            new BookingQuery(view, day, now, search, customerId, page, pageSize));

        // Oplysninger om siderne sendes i headers, så svaret stadig er en liste af bookinger.
        Response.Headers["X-Total-Count"] = result.TotalCount.ToString();
        Response.Headers["X-Page"] = result.Page.ToString();
        Response.Headers["X-Page-Size"] = result.PageSize.ToString();
        return Ok(result.Items);
    }

    // Antal bookinger pr. visning til fanerne på personalesiden.
    [HttpGet("summary")]
    [Authorize(Roles = StaffRoles)]
    public async Task<IActionResult> GetSummary([FromQuery] DateTime? date)
    {
        var now = DateTime.UtcNow;
        var day = DateTime.SpecifyKind((date ?? now).Date, DateTimeKind.Utc);
        return Ok(await _bookingService.CountBookingsByViewAsync(day, now));
    }

    // Personale: bekræft afhentning.
    [HttpPost("{bookingId:int}/pickup")]
    [Authorize(Roles = StaffRoles)]
    public async Task<IActionResult> ConfirmPickup(int bookingId)
    {
        var result = await _bookingService.ConfirmPickupAsync(bookingId);
        return result.Success ? Ok(result.Booking) : BadRequest(result.Error);
    }

    // Personale: registrer aflevering.
    [HttpPost("{bookingId:int}/return")]
    [Authorize(Roles = StaffRoles)]
    public async Task<IActionResult> RegisterReturn(int bookingId)
    {
        var result = await _bookingService.RegisterReturnAsync(bookingId);
        return result.Success ? Ok(result.Booking) : BadRequest(result.Error);
    }

    // En kunde (sub-claim i JWT) må kun handle på egne vegne; Admin/Employee må alle.
    private bool IsStaff() =>
        User.IsInRole(nameof(UserRole.Admin)) || User.IsInRole(nameof(UserRole.Employee));

    private bool IsSelfOrStaff(int customerId)
    {
        if (IsStaff())
            return true;

        return User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value == customerId.ToString();
    }
}
