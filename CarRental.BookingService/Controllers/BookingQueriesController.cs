using CarRental.BookingService.Auth;
using CarRental.BookingService.Queries;
using CarRental.Shared.DTOs;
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

    // Krav: booking-historik, nyeste først, én side ad gangen (?page=1&pageSize=20, maks. 100).
    // Body er et JSON-array (v1-kontrakten); antal og sider sendes som headers:
    // X-Total-Count, X-Page, X-Page-Size, X-Total-Pages.
    [HttpGet("history/{customerId:int}")]
    public async Task<ActionResult<IReadOnlyList<BookingView>>> GetHistory(
        int customerId, [FromQuery] int? page, [FromQuery] int? pageSize)
    {
        if (!User.IsSelfOrStaff(customerId))
            return Forbid();

        var (p, size) = PagedResult<BookingView>.Normalize(page, pageSize);
        return Paged(await _queries.GetCustomerHistoryAsync(customerId, p, size));
    }

    // Personale: oversigt over bookinger, fx alle ventende eller alle for én bil i en periode.
    // Eksempel: GET /api/v1/bookings?status=Pending&carId=2&page=1&pageSize=20
    // Personalesidens faner: ?view=pickups|returns|active|overdue|all (&day=2026-12-07)
    // Søgning: &search=porsche (bookingnr. eller bil) og &customerIds=2&customerIds=5
    [HttpGet]
    [Authorize(Roles = StaffRoles)]
    public async Task<ActionResult<IReadOnlyList<BookingView>>> Search([FromQuery] BookingFilter filter) =>
        Paged(await _queries.SearchAsync(filter));

    // Personale: antal bookinger i hver visning (til fanerne på personalesiden).
    [HttpGet("summary")]
    [Authorize(Roles = StaffRoles)]
    public async Task<ActionResult<Dictionary<string, int>>> Summary([FromQuery] DateTime? day) =>
        Ok(await _queries.CountByViewAsync(day));

    private ActionResult<IReadOnlyList<BookingView>> Paged(PagedResult<BookingView> result)
    {
        Response.Headers["X-Total-Count"] = result.TotalCount.ToString();
        Response.Headers["X-Page"] = result.Page.ToString();
        Response.Headers["X-Page-Size"] = result.PageSize.ToString();
        Response.Headers["X-Total-Pages"] = result.TotalPages.ToString();
        return Ok(result.Items);
    }
}
