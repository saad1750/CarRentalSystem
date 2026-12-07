using CarRental.CarService.Data;
using CarRental.CarService.Models;
using CarRental.CarService.ReadModel;
using CarRental.Shared.DTOs;
using CarRental.Shared.Enums;
using Microsoft.EntityFrameworkCore;
using CarSvc = CarRental.CarService.Services.CarService;

namespace CarRental.CarService.Tests;

// Integrationstest: Car Service testes mod en rigtig PostgreSQL i Docker
// (Testcontainers, fælles container i TestDatabase). Det er nødvendigt, fordi reservationen bruger en PostgreSQL advisory lock og transaktion.
// Kræver at Docker Desktop kører.
[TestFixture]
public class CarServiceTests
{
    private CarSvc _sut = null!;
    private CarQueryService _queries = null!;

    [SetUp]
    public async Task SetUp()
    {
        // Hver test starter med tomme tabeller og id'er fra 1 (fælles container, se TestDatabase).
        await TestDatabase.ClearAsync();

        _sut = new CarSvc(NewContext());
        _queries = new CarQueryService(new TestDbContextFactory(NewContext));
    }

    private static CarDbContext NewContext() => TestDatabase.NewContext();

    private sealed class TestDbContextFactory(Func<CarDbContext> create) : IDbContextFactory<CarDbContext>
    {
        public CarDbContext CreateDbContext() => create();
    }

    // Fast periode til reservationstestene (UTC).
    private static readonly DateTime Mar1 = new(2027, 3, 1, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Mar4 = new(2027, 3, 4, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Mar10 = new(2027, 3, 10, 9, 0, 0, DateTimeKind.Utc);

    private Task<Car> AddCarAsync(CarType type = CarType.Compact, int seats = 5, decimal price = 399m,
        string location = "København", CarAvailabilityStatus status = CarAvailabilityStatus.Available)
    {
        return new CarSvc(NewContext()).AddCarAsync(new Car
        {
            Make = "VW", Model = "Golf", Type = type, PassengerCapacity = seats,
            PricePerDay = price, Location = location, Status = status
        });
    }

    // ---------- Søgning (CQRS query-side / read-model) ----------

    [Test]
    public async Task Search_ByLocation_IsCaseInsensitive()
    {
        var car = await AddCarAsync(location: "Roskilde");
        await AddCarAsync(location: "Aarhus");

        var result = await _queries.SearchAsync(new CarSearchCriteria(Location: "ROSKILDE"));

        Assert.That(result.Select(c => c.CarId), Is.EqualTo(new[] { car.Id }));
    }

    [Test]
    public async Task Search_ByType_ReturnsOnlyThatType()
    {
        await AddCarAsync(CarType.SUV);
        await AddCarAsync(CarType.Economy);

        var result = await _queries.SearchAsync(new CarSearchCriteria(Type: CarType.SUV));

        Assert.That(result, Has.Count.EqualTo(1));
        Assert.That(result[0].Type, Is.EqualTo(CarType.SUV));
    }

    [Test]
    public async Task Search_SkipsCarsInMaintenance()
    {
        await AddCarAsync(status: CarAvailabilityStatus.InMaintenance);

        var result = await _queries.SearchAsync(new CarSearchCriteria());

        Assert.That(result, Is.Empty);
    }

    // ---------- Sidevisning ----------

    [Test]
    public async Task SearchPage_ReturnsOnePageAndTheTotal()
    {
        var cheap = await AddCarAsync(price: 300m);
        var middle = await AddCarAsync(price: 400m);
        var expensive = await AddCarAsync(price: 500m);

        var first = await _queries.SearchPageAsync(new CarSearchCriteria(), page: 1, pageSize: 2);
        var second = await _queries.SearchPageAsync(new CarSearchCriteria(), page: 2, pageSize: 2);

        Assert.That(first.Items.Select(c => c.CarId), Is.EqualTo(new[] { cheap.Id, middle.Id })); // billigste først
        Assert.That(second.Items.Select(c => c.CarId), Is.EqualTo(new[] { expensive.Id }));
        Assert.That(first.TotalCount, Is.EqualTo(3));
        Assert.That(first.TotalPages, Is.EqualTo(2));
        Assert.That(first.HasNextPage, Is.True);
        Assert.That(second.HasNextPage, Is.False);
        Assert.That(second.HasPreviousPage, Is.True);
    }

    [Test]
    public async Task SearchPage_CountsOnlyMatchingCars()
    {
        await AddCarAsync(CarType.SUV);
        await AddCarAsync(CarType.SUV);
        await AddCarAsync(CarType.Economy);

        var result = await _queries.SearchPageAsync(new CarSearchCriteria(Type: CarType.SUV), page: 1, pageSize: 1);

        Assert.That(result.Items, Has.Count.EqualTo(1));
        Assert.That(result.TotalCount, Is.EqualTo(2));
    }

    [Test]
    public async Task SearchPage_InvalidValues_AreCorrected()
    {
        await AddCarAsync();

        var result = await _queries.SearchPageAsync(new CarSearchCriteria(), page: 0, pageSize: 1000);

        Assert.That(result.Page, Is.EqualTo(1));
        Assert.That(result.PageSize, Is.EqualTo(PagedResult<CarListing>.MaxPageSize));
        Assert.That(result.Items, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task SearchPage_PageAfterTheLast_IsEmpty()
    {
        await AddCarAsync();

        var result = await _queries.SearchPageAsync(new CarSearchCriteria(), page: 5, pageSize: 10);

        Assert.That(result.Items, Is.Empty);
        Assert.That(result.TotalCount, Is.EqualTo(1));
    }

    // ---------- Tilgængelighed og reservation ----------

    [Test]
    public async Task AddCar_GetsIdFromDatabase()
    {
        var first = await AddCarAsync();
        var second = await AddCarAsync();

        Assert.That(first.Id, Is.GreaterThan(0));
        Assert.That(second.Id, Is.GreaterThan(first.Id));
    }

    [Test]
    public async Task CheckAvailability_AvailableCar_ReturnsPrice()
    {
        var car = await AddCarAsync(price: 649m);

        var result = await _sut.CheckAvailabilityAsync(new CarAvailabilityRequestDto { CarId = car.Id });

        Assert.That(result.IsAvailable, Is.True);
        Assert.That(result.PricePerDay, Is.EqualTo(649m));
    }

    [Test]
    public async Task CheckAvailability_UnknownCar_IsNotAvailable()
    {
        var result = await _sut.CheckAvailabilityAsync(new CarAvailabilityRequestDto { CarId = 999 });

        Assert.That(result.IsAvailable, Is.False);
    }

    [Test]
    public async Task TryReserve_SamePeriod_FirstWins_SecondIsRejected()
    {
        // Krav: først-til-mølle, aldrig double booking.
        var car = await AddCarAsync();

        var first = await _sut.TryReserveAsync(car.Id, Mar1, Mar4);
        var second = await new CarSvc(NewContext()).TryReserveAsync(car.Id, Mar1.AddDays(1), Mar10); // overlapper

        Assert.That(first, Is.True);
        Assert.That(second, Is.False);
    }

    [Test]
    public async Task TryReserve_DifferentPeriods_BothSucceed()
    {
        // En bil booket i én periode kan stadig bookes i en anden.
        var car = await AddCarAsync();

        var first = await _sut.TryReserveAsync(car.Id, Mar1, Mar4);
        var second = await new CarSvc(NewContext()).TryReserveAsync(car.Id, Mar4, Mar10); // starter når den første slutter

        Assert.That(first, Is.True);
        Assert.That(second, Is.True);
    }

    [Test]
    public async Task TryReserve_TenCustomersAtTheSameTime_OnlyOneWins()
    {
        var car = await AddCarAsync();

        // 10 samtidige requests for samme periode, hver med sin egen forbindelse (som 10 kunder).
        var results = await Task.WhenAll(Enumerable.Range(0, 10)
            .Select(_ => new CarSvc(NewContext()).TryReserveAsync(car.Id, Mar1, Mar4)));

        Assert.That(results.Count(r => r), Is.EqualTo(1));
    }

    [Test]
    public async Task TryReserve_CarInMaintenance_IsRejected()
    {
        var car = await AddCarAsync(status: CarAvailabilityStatus.InMaintenance);

        Assert.That(await _sut.TryReserveAsync(car.Id, Mar1, Mar4), Is.False);
    }

    [Test]
    public async Task Release_MakesPeriodBookableAgain()
    {
        var car = await AddCarAsync();
        await _sut.TryReserveAsync(car.Id, Mar1, Mar4);

        await new CarSvc(NewContext()).ReleaseAsync(car.Id, Mar1, Mar4);

        Assert.That(await new CarSvc(NewContext()).TryReserveAsync(car.Id, Mar1, Mar4), Is.True);
    }

    [Test]
    public async Task CheckAvailability_ReservedPeriod_IsNotAvailable_OtherPeriodIs()
    {
        var car = await AddCarAsync();
        await _sut.TryReserveAsync(car.Id, Mar1, Mar4);

        var inPeriod = await _sut.CheckAvailabilityAsync(new CarAvailabilityRequestDto { CarId = car.Id, StartDate = Mar1, EndDate = Mar4 });
        var later = await _sut.CheckAvailabilityAsync(new CarAvailabilityRequestDto { CarId = car.Id, StartDate = Mar4, EndDate = Mar10 });

        Assert.That(inPeriod.IsAvailable, Is.False);
        Assert.That(later.IsAvailable, Is.True);
    }

    [Test]
    public async Task Release_CarInMaintenance_StaysInMaintenance()
    {
        var car = await AddCarAsync(status: CarAvailabilityStatus.InMaintenance);

        await _sut.ReleaseAsync(car.Id, Mar1, Mar4);

        var result = await _sut.CheckAvailabilityAsync(new CarAvailabilityRequestDto { CarId = car.Id });
        Assert.That(result.IsAvailable, Is.False);
    }

    [Test]
    public async Task Search_FilterOnPassengersAndPrice_CheapestFirst()
    {
        // Samme forfiltrering som AI-anbefalingen bruger, før kandidaterne sendes til Ollama.
        var cheap = await AddCarAsync(seats: 7, price: 500m);
        var expensive = await AddCarAsync(seats: 9, price: 900m);
        await AddCarAsync(seats: 8, price: 2000m);   // for dyr
        await AddCarAsync(seats: 4, price: 100m);    // for få pladser

        var result = await _queries.SearchAsync(new CarSearchCriteria(MaxPricePerDay: 1000m, MinPassengers: 7));

        Assert.That(result.Select(c => c.CarId), Is.EqualTo(new[] { cheap.Id, expensive.Id }));
    }

    [Test]
    public async Task Search_WithDates_HidesCarsReservedInThatPeriod_ShowsThemOtherDates()
    {
        // Krav: søg ledige biler på dato.
        var booked = await AddCarAsync();
        var free = await AddCarAsync();
        await _sut.TryReserveAsync(booked.Id, Mar1, Mar4);

        var inPeriod = await _queries.SearchAsync(new CarSearchCriteria(From: Mar1.AddDays(1), To: Mar10));
        var later = await _queries.SearchAsync(new CarSearchCriteria(From: Mar4, To: Mar10));

        Assert.That(inPeriod.Select(c => c.CarId), Is.EqualTo(new[] { free.Id }));
        Assert.That(later.Select(c => c.CarId), Is.EquivalentTo(new[] { booked.Id, free.Id }));
    }

    [Test]
    public async Task Search_WithDates_ReleasedCarIsBack()
    {
        var car = await AddCarAsync();
        await _sut.TryReserveAsync(car.Id, Mar1, Mar4);
        Assert.That(await _queries.SearchAsync(new CarSearchCriteria(From: Mar1, To: Mar4)), Is.Empty);

        await new CarSvc(NewContext()).ReleaseAsync(car.Id, Mar1, Mar4);

        Assert.That((await _queries.SearchAsync(new CarSearchCriteria(From: Mar1, To: Mar4))).Select(c => c.CarId),
            Is.EqualTo(new[] { car.Id }));
    }

    [Test]
    public async Task ReadModel_UpdateCar_IsProjected()
    {
        var car = await AddCarAsync(price: 399m);
        car.PricePerDay = 449m;

        await _sut.UpdateCarAsync(car);

        var listing = await _queries.GetByIdAsync(car.Id);
        Assert.That(listing!.PricePerDay, Is.EqualTo(449m));
        Assert.That(listing.DisplayName, Is.EqualTo("VW Golf"));
    }

    [Test]
    public async Task ReadModel_Rebuild_RestoresMissingListings()
    {
        var car = await AddCarAsync();
        await using (var db = NewContext())
            await db.CarListings.ExecuteDeleteAsync(); // simulér at read-modellen er tabt

        await using (var db = NewContext())
            await CarListingProjector.RebuildAsync(db);

        Assert.That(await _queries.GetByIdAsync(car.Id), Is.Not.Null);
    }

    // ---------- Admin: flådestyring ----------

    [Test]
    public async Task UpdateCar_ChangesPrice()
    {
        var car = await AddCarAsync(price: 399m);
        car.PricePerDay = 449m;

        var updated = await _sut.UpdateCarAsync(car);

        Assert.That(updated!.PricePerDay, Is.EqualTo(449m));
    }

    [Test]
    public async Task UpdateCar_UnknownCar_ReturnsNull()
    {
        var result = await _sut.UpdateCarAsync(new Car { Id = 999 });

        Assert.That(result, Is.Null);
    }

    // ---------- Tombstone ----------

    [Test]
    public async Task RemoveCar_SecondDeleteReturnsFalse()
    {
        var car = await AddCarAsync();

        Assert.That(await _sut.RemoveCarAsync(car.Id), Is.True);
        Assert.That(await _sut.RemoveCarAsync(car.Id), Is.False);
    }

    [Test]
    public async Task RemoveCar_KeepsRowAsTombstone()
    {
        var car = await AddCarAsync();

        await _sut.RemoveCarAsync(car.Id);

        await using var db = NewContext();
        var row = await db.Cars.IgnoreQueryFilters().SingleAsync(c => c.Id == car.Id);
        Assert.That(row.IsDeleted, Is.True);
        Assert.That(row.DeletedAt, Is.Not.Null);
        Assert.That(await db.Cars.AnyAsync(c => c.Id == car.Id), Is.False, "query filter skal skjule den");
    }

    [Test]
    public async Task RemoveCar_IsHiddenFromSearch_AndCannotBeReserved()
    {
        var car = await AddCarAsync();

        await _sut.RemoveCarAsync(car.Id);

        Assert.That(await _queries.SearchAsync(new CarSearchCriteria()), Is.Empty);
        Assert.That(await _sut.TryReserveAsync(car.Id, Mar1, Mar4), Is.False);
        var availability = await _sut.CheckAvailabilityAsync(new CarAvailabilityRequestDto { CarId = car.Id });
        Assert.That(availability.IsAvailable, Is.False);
    }

    [Test]
    public async Task RemoveCar_ShowsUpInDeletedList()
    {
        var car = await AddCarAsync();

        await _sut.RemoveCarAsync(car.Id);

        var deleted = await _queries.GetDeletedAsync();
        Assert.That(deleted.Select(c => c.Id), Is.EqualTo(new[] { car.Id }));
    }

    // ---------- Personale: driftsstatus (fx på værksted efter aflevering) ----------

    [Test]
    public async Task SetStatus_InMaintenance_HidesCarFromSearch_AndBlocksBooking()
    {
        var car = await AddCarAsync();

        var updated = await _sut.SetStatusAsync(car.Id, CarAvailabilityStatus.InMaintenance);

        Assert.That(updated!.Status, Is.EqualTo(CarAvailabilityStatus.InMaintenance));
        Assert.That(await _queries.SearchAsync(new CarSearchCriteria()), Is.Empty);
        var availability = await _sut.CheckAvailabilityAsync(new CarAvailabilityRequestDto { CarId = car.Id });
        Assert.That(availability.IsAvailable, Is.False);
    }

    [Test]
    public async Task SetStatus_BackToAvailable_CarCanBeFoundAgain()
    {
        var car = await AddCarAsync(status: CarAvailabilityStatus.InMaintenance);

        await _sut.SetStatusAsync(car.Id, CarAvailabilityStatus.Available);

        Assert.That((await _queries.SearchAsync(new CarSearchCriteria())).Select(c => c.CarId), Is.EqualTo(new[] { car.Id }));
    }

    [Test]
    public async Task SetStatus_UnknownCar_ReturnsNull()
    {
        Assert.That(await _sut.SetStatusAsync(999, CarAvailabilityStatus.InMaintenance), Is.Null);
    }

    // Security: medarbejdere må ændre status, men kun admin må tilføje, rette og fjerne biler.
    [TestCase(nameof(CarRental.CarService.Controllers.CarController.SetStatus), "Admin,Employee")]
    [TestCase(nameof(CarRental.CarService.Controllers.CarController.AddCar), "Admin")]
    [TestCase(nameof(CarRental.CarService.Controllers.CarController.UpdateCar), "Admin")]
    [TestCase(nameof(CarRental.CarService.Controllers.CarController.RemoveCar), "Admin")]
    public void FleetEndpoints_RequireTheRightRoles(string action, string roles)
    {
        var method = typeof(CarRental.CarService.Controllers.CarController).GetMethod(action)!;
        var authorize = method.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), false)
            .Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().Single();

        Assert.That(authorize.Roles, Is.EqualTo(roles));
    }
}
