using CarRental.CarService.Models;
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

    private readonly ICarService _carService;

    // Sat op via DI i Program.cs.
    public CarController(ICarService carService)
    {
        _carService = carService;
    }

    // Krav: søgning/filtrering på lokation, dato, biltype.
    [HttpGet("search")]
    [AllowAnonymous]
    public async Task<IActionResult> Search(
        [FromQuery] string? location,
        [FromQuery] CarType? type,
        [FromQuery] DateTime? startDate,
        [FromQuery] DateTime? endDate)
    {
        var cars = await _carService.SearchAsync(location, type, startDate, endDate);
        return Ok(cars);
    }

    // Krav: AI-anbefaling ud fra passagerer og prisinterval.
    [HttpGet("recommendations")]
    [AllowAnonymous]
    public async Task<IActionResult> GetRecommendations([FromQuery] int passengers, [FromQuery] decimal maxPrice)
    {
        var recommendations = await _carService.GetAiRecommendationsAsync(passengers, maxPrice);
        return Ok(recommendations);
    }

    // Kaldes af Booking Service.
    [HttpPost("availability")]
    public async Task<IActionResult> CheckAvailability(CarAvailabilityRequestDto request)
    {
        var result = await _carService.CheckAvailabilityAsync(request);
        return Ok(result);
    }

    // Kaldes af Booking Service når en booking oprettes.
    [HttpPost("{carId:int}/reserve")]
    public async Task<IActionResult> Reserve(int carId)
    {
        var success = await _carService.TryReserveAsync(carId);
        return success ? Ok() : Conflict("Car is no longer available.");
    }

    // Kaldes af Booking Service ved annullering eller fejlet betaling.
    [HttpPost("{carId:int}/release")]
    public async Task<IActionResult> Release(int carId)
    {
        await _carService.ReleaseAsync(carId);
        return Ok();
    }

    // --- Admin flådestyring ---
    // Krav: admin kan tilføje/opdatere/fjerne biler.

    [HttpPost]
    [Authorize(Roles = AdminRole)]
    public async Task<IActionResult> AddCar(Car car)
    {
        var created = await _carService.AddCarAsync(car);
        return CreatedAtAction(nameof(Search), new { id = created.Id }, created);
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

    [HttpDelete("{carId:int}")]
    [Authorize(Roles = AdminRole)]
    public async Task<IActionResult> RemoveCar(int carId)
    {
        var removed = await _carService.RemoveCarAsync(carId);
        return removed ? NoContent() : NotFound();
    }
}
