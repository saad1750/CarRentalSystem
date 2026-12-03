using CarRental.BookingService.Auth;
using CarRental.BookingService.Queries;
using CarRental.Shared.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CarRental.BookingService.Controllers;

// CQRS: læsesiden af REST-API'et. Kun GET, og kun via IBookingQueries.
// Ændringer ligger i BookingController (kommandosiden).
//
// Adgang (JWT fra User Service): en kunde må kun se sine egne bookinger;
// Admin/Employee må se alle og bruge oversigten.
[ApiController]
[Route("api/v1/bookings")]
[Route("api/booking")] // forældet (deprecated) – brug /api/v1/bookings
[Authorize]
public class BookingQueriesController : ControllerBase
{
    private const string StaffRoles = nameof(UserRole.Admin) + "," + nameof(UserRole.Employee);

    private readonly IBookingQueries _queries;

    public BookingQueriesController(IBookingQueries queries)
    {
        _queries = queries;
    }

    // Én booking.
    [HttpGet("{bookingId:int}")]
    public async Task<ActionResult<BookingView>> GetBooking(int bookingId)
    {
        var booking = await _queries.GetBookingAsync(bookingId);
        if (booking is null)
            return NotFound();

        return User.IsSelfOrStaff(booking.CustomerId) ? Ok(booking) : Forbid();
    }

    // Krav: booking-historik.
    [HttpGet("history/{customerId:int}")]
    public async Task<ActionResult<List<BookingView>>> GetHistory(int customerId)
    {
        if (!User.IsSelfOrStaff(customerId))
            return Forbid();

        return Ok(await _queries.GetCustomerHistoryAsync(customerId));
    }

    // Personale: oversigt over bookinger, fx alle ventende eller alle for én bil i en periode.
    // Eksempel: GET /api/v1/bookings?status=Pending&carId=2&page=1&pageSize=20
    [HttpGet]
    [Authorize(Roles = StaffRoles)]
    public async Task<ActionResult<List<BookingView>>> Search([FromQuery] BookingFilter filter) =>
        Ok(await _queries.SearchAsync(filter));
}
