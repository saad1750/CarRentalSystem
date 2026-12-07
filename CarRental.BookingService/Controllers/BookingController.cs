using CarRental.BookingService.Auth;
using CarRental.BookingService.Queries;
using CarRental.BookingService.Services;
using CarRental.Shared.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CarRental.BookingService.Controllers;

// CQRS: kommandosiden af REST-API'et. Alt der ændrer en booking går gennem
// IBookingService. Forespørgsler (GET) ligger i BookingQueriesController.
//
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
    private readonly IBookingQueries _queries;

    // Sat op via DI i Program.cs.
    public BookingController(IBookingService bookingService, IBookingQueries queries)
    {
        _bookingService = bookingService;
        _queries = queries;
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
        if (!User.IsSelfOrStaff(request.CustomerId))
            return Forbid();

        if (idempotencyKey is not null && (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > 100))
            return BadRequest("Idempotency-Key must be between 1 and 100 characters.");

        var result = await _bookingService.CreateBookingAsync(
            request.CustomerId, request.CarId, request.StartDate, request.EndDate, idempotencyKey);

        if (result.IsConflict)
            return Conflict(result.Error);

        if (result.IsReplay)
            Response.Headers["Idempotent-Replayed"] = "true";

        return ToResponse(result);
    }

    // Krav: annullering af booking. En kunde må kun annullere sine egne; Admin/Employee må alle.
    [HttpPost("{bookingId:int}/cancel")]
    public async Task<IActionResult> CancelBooking(int bookingId)
    {
        // En kunde må kun annullere sine egne bookinger (404 hvis den ikke findes, 403 hvis det er en andens).
        var booking = await _queries.GetBookingAsync(bookingId);
        if (booking is null)
            return NotFound();
        if (!User.IsSelfOrStaff(booking.CustomerId))
            return Forbid();

        // Booking Service tjekker også selv ejeren (forsvar i dybden), hvis den kaldes af en kunde.
        int? requestedBy = User.IsStaff() ? null : booking.CustomerId;
        var result = await _bookingService.CancelBookingAsync(bookingId, requestedBy);
        if (result.IsForbidden)
            return Forbid();
        return ToResponse(result);
    }

    // Kaldes af Payment Service efter vellykket betaling.
    [HttpPost("{bookingId:int}/confirm")]
    [Authorize(Roles = StaffRoles)]
    public async Task<IActionResult> ConfirmBooking(int bookingId)
    {
        var result = await _bookingService.ConfirmBookingAsync(bookingId);
        return ToResponse(result);
    }

    // Personale: bekræft afhentning.
    [HttpPost("{bookingId:int}/pickup")]
    [Authorize(Roles = StaffRoles)]
    public async Task<IActionResult> ConfirmPickup(int bookingId)
    {
        var result = await _bookingService.ConfirmPickupAsync(bookingId);
        return ToResponse(result);
    }

    // Personale: registrer aflevering.
    [HttpPost("{bookingId:int}/return")]
    [Authorize(Roles = StaffRoles)]
    public async Task<IActionResult> RegisterReturn(int bookingId)
    {
        var result = await _bookingService.RegisterReturnAsync(bookingId);
        return ToResponse(result);
    }

    // Kommandoer svarer med læsemodellen (BookingView), så sagaens interne felter
    // (fx CarReleasePending) ikke bliver en del af API'et.
    private IActionResult ToResponse(BookingResult result) =>
        result.Success && result.Booking is not null
            ? Ok(BookingView.From(result.Booking))
            : BadRequest(result.Error);
}
