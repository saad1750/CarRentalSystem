using CarRental.CarService.Contracts;
using CarRental.CarService.Ai;
using CarRental.CarService.Models;
using CarRental.CarService.ReadModel;
using CarRental.CarService.Services;
using CarRental.Shared.DTOs;
using CarRental.Shared.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CarRental.CarService.Controllers;

// Adgang:
//  - søgning og anbefalinger er åbne, så alle kan se biler uden at logge ind
//  - availability/reserve/release kaldes af Booking Service (service-til-service, uden
//    brugerens token) og er derfor åbne her; de er ikke tænkt til brug fra frontend
//  - tilføj/ret/fjern bil kræver rollen Admin (JWT fra User Service)
// Versionering: /api/v1/cars er den officielle route. /api/car beholdes, så Booking Service
// og eksisterende klienter ikke går i stykker.
[ApiController]
[Route("api/v1/cars")]
[Route("api/car")] // forældet (deprecated) – brug /api/v1/cars
public class CarController : ControllerBase
{
    private const string AdminRole = nameof(UserRole.Admin);

    private readonly ICarService _carService;                    // CQRS: commands (write-model)
    private readonly ICarQueryService _queries;                  // CQRS: queries (read-model)
    private readonly ICarRecommendationService _recommendations; // AI (Ollama)

    // Sat op via DI i Program.cs.
    public CarController(ICarService carService, ICarQueryService queries, ICarRecommendationService recommendations)
    {
        _carService = carService;
        _queries = queries;
        _recommendations = recommendations;
    }

    // Krav: søgning/filtrering. Læser read-modellen (samme data som GraphQL "cars").
    // startDate/endDate tages imod for bagudkompatibilitet; ledighed i perioden afgøres af Booking Service.
    [HttpGet("search")]
    [AllowAnonymous]
    public async Task<IActionResult> Search(
        [FromQuery] string? location,
        [FromQuery] CarType? type,
        [FromQuery] DateTime? startDate,
        [FromQuery] DateTime? endDate,
        [FromQuery] decimal? maxPricePerDay,
        [FromQuery] int? minPassengers,
        CancellationToken ct)
    {
        var cars = await _queries.SearchAsync(
            new CarSearchCriteria(location, type, maxPricePerDay, minPassengers, From: startDate, To: endDate), ct);
        return Ok(cars.Select(CarSummaryDto.From));
    }

    [HttpGet("{carId:int}")]
    [AllowAnonymous]
    public async Task<IActionResult> GetById(int carId, CancellationToken ct)
    {
        var car = await _queries.GetByIdAsync(carId, ct);
        return car is null ? NotFound() : Ok(CarSummaryDto.From(car));
    }

    // Krav: AI-anbefaling ud fra passagerer, prisinterval og kundens ønsker (Ollama, med fallback).
    [HttpGet("recommendations")]
    [AllowAnonymous]
    public async Task<IActionResult> GetRecommendations(
        [FromQuery] int passengers, [FromQuery] decimal maxPrice, [FromQuery] string? wishes, CancellationToken ct)
    {
        var result = await _recommendations.RecommendAsync(passengers, maxPrice, wishes, ct);
        return Ok(result);
    }

    // Admin: tombstones – biler der er "slettet", men stadig findes af hensyn til historik.
    [HttpGet("deleted")]
    [Authorize(Roles = AdminRole)]
    public async Task<IActionResult> GetDeleted(CancellationToken ct)
    {
        return Ok(await _queries.GetDeletedAsync(ct));
    }

    // Kaldes af Booking Service.
    [HttpPost("availability")]
    public async Task<IActionResult> CheckAvailability(CarAvailabilityRequestDto request)
    {
        var result = await _carService.CheckAvailabilityAsync(request);
        return Ok(result);
    }

    // Perioden en bil reserveres eller frigives for.
    public record ReservationRequest(DateTime StartDate, DateTime EndDate);

    // Kaldes af Booking Service når en booking oprettes. 409 hvis perioden overlapper en anden reservation.
    [HttpPost("{carId:int}/reserve")]
    public async Task<IActionResult> Reserve(int carId, ReservationRequest request)
    {
        if (request.EndDate <= request.StartDate)
            return BadRequest("End date must be after start date.");

        var success = await _carService.TryReserveAsync(carId, request.StartDate, request.EndDate);
        return success ? Ok() : Conflict("Car is already booked in this period.");
    }

    // Kaldes af Booking Service ved annullering, fejlet betaling eller aflevering.
    [HttpPost("{carId:int}/release")]
    public async Task<IActionResult> Release(int carId, ReservationRequest request)
    {
        await _carService.ReleaseAsync(carId, request.StartDate, request.EndDate);
        return Ok();
    }

    // --- Admin flådestyring ---
    // Krav: admin kan tilføje/opdatere/fjerne biler.

    [HttpPost]
    [Authorize(Roles = AdminRole)]
    public async Task<IActionResult> AddCar(Car car)
    {
        var created = await _carService.AddCarAsync(car);
        return CreatedAtAction(nameof(GetById), new { carId = created.Id }, created);
    }

    [HttpPut("{carId:int}")]
    [Authorize(Roles = AdminRole)]
    public async Task<IActionResult> UpdateCar(int carId, Car car)
    {
        if (carId != car.Id)
            return BadRequest("Route id and body id must match.");

        var updated = await _carService.UpdateCarAsync(car);
        return updated is null ? NotFound() : Ok(updated);
    }

    // Tombstone: bilen markeres som slettet, rækken bliver liggende.
    [HttpDelete("{carId:int}")]
    [Authorize(Roles = AdminRole)]
    public async Task<IActionResult> RemoveCar(int carId)
    {
        var removed = await _carService.RemoveCarAsync(carId);
        return removed ? NoContent() : NotFound();
    }
}
