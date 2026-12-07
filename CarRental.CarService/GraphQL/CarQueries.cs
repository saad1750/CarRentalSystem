using CarRental.CarService.Ai;
using CarRental.CarService.ReadModel;
using CarRental.Shared.DTOs;
using CarRental.Shared.Enums;
using HotChocolate;

namespace CarRental.CarService.GraphQL;

// GraphQL er CQRS' læse-API: kun queries, ingen mutations. Alt der ændrer data går
// gennem den versionerede REST-API (Controllers/CarController.cs).
//
// Endpoint: /graphql  (i Development åbner samme URL GraphQL-IDE'en Banana Cake Pop)
//
// Eksempel (sidevisning):
//   query {
//     carsPage(location: "København", type: SUV, maxPricePerDay: 800, page: 1, pageSize: 12,
//              from: "2027-03-01T09:00:00Z", to: "2027-03-04T09:00:00Z") {
//       totalCount totalPages hasNextPage
//       items { carId displayName type passengerCapacity pricePerDay }
//     }
//   }
public class CarQueries
{
    // Søgning i read-modellen med sidevisning. Klienten vælger selv hvilke felter den vil have.
    // pageSize er standard 12 (ét gitter på forsiden) og højst 100.
    public async Task<CarPage> GetCarsPage(
        [Service] ICarQueryService queries,
        string? location = null,
        CarType? type = null,
        decimal? maxPricePerDay = null,
        int? minPassengers = null,
        bool onlyAvailable = true,
        int page = 1,
        int pageSize = CarPage.DefaultPageSize,
        DateTime? from = null,
        DateTime? to = null,
        string? sort = null,
        CancellationToken cancellationToken = default)
    {
        // sort: "price-asc" (standard), "price-desc" eller "seats".
        // from/to: kun biler uden reservation i perioden (krav: søg på dato).
        var result = await queries.SearchPageAsync(
            new CarSearchCriteria(location, type, maxPricePerDay, minPassengers, onlyAvailable, from, to, sort),
            page, pageSize, cancellationToken);

        return CarPage.From(result);
    }

    // Uden sidevisning: returnerer alle matchende biler. Beholdes, så eksisterende klienter
    // ikke går i stykker, men er markeret som forældet i skemaet.
    [GraphQLDeprecated("Returns every matching car at once. Use carsPage, which is paginated.")]
    public Task<List<CarListing>> GetCars(
        [Service] ICarQueryService queries,
        string? location = null,
        CarType? type = null,
        decimal? maxPricePerDay = null,
        int? minPassengers = null,
        bool onlyAvailable = true,
        DateTime? from = null,
        DateTime? to = null,
        CancellationToken cancellationToken = default) =>
        queries.SearchAsync(
            new CarSearchCriteria(location, type, maxPricePerDay, minPassengers, onlyAvailable, from, to),
            cancellationToken);

    public Task<CarListing?> GetCarById(
        int carId,
        [Service] ICarQueryService queries,
        CancellationToken cancellationToken) =>
        queries.GetByIdAsync(carId, cancellationToken);

    //   query {
    //     recommendCars(passengers: 5, maxPricePerDay: 900, wishes: "Familieferie med meget bagage") {
    //       source
    //       recommendations { reason car { carId displayName pricePerDay } }
    //     }
    //   }
    public Task<CarRecommendationResult> RecommendCars(
        int passengers,
        decimal maxPricePerDay,
        [Service] ICarRecommendationService recommendations,
        string? wishes = null,
        CancellationToken cancellationToken = default) =>
        recommendations.RecommendAsync(passengers, maxPricePerDay, wishes, cancellationToken);
}
