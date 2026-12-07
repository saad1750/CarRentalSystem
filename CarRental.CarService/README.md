# Car Service

Owns the car fleet: which cars exist, where they are, what they cost, and whether they are free.

## Responsibilities

- Search and filter cars on location, car type and dates
- Recommend cars from the number of passengers and a maximum price per day
- Check availability and reserve or release a car (called by Booking Service)
- Fleet management for admins: add, update and remove cars
- Store cars in its own database (`cardb`)

## REST API (v1)

| Method | Endpoint | Access | Description |
|---|---|---|---|
| GET | `/api/v1/cars/search?location=&type=&startDate=&endDate=&page=&pageSize=` | Anonymous | Search for available cars, one page at a time (default 20, max 100). The body is a JSON array; the headers `X-Total-Count`, `X-Page`, `X-Page-Size` and `X-Total-Pages` tell how many there are in total |
| GET | `/api/v1/cars/recommendations?passengers=&maxPrice=` | Anonymous | Cars with enough seats under the price, cheapest first |
| POST | `/api/v1/cars/availability` | Service-to-service | Is the car free in the period, and what does it cost |
| POST | `/api/v1/cars/{carId}/reserve` | Service-to-service | Reserve the car. `409 Conflict` if someone else got it first |
| POST | `/api/v1/cars/{carId}/release` | Service-to-service | Make the car bookable again (cancellation or failed payment) |
| POST | `/api/v1/cars` | Admin | Add a car |
| PUT | `/api/v1/cars/{carId}` | Admin | Update a car |
| DELETE | `/api/v1/cars/{carId}` | Admin | Remove a car |

`/api/car/...` still works but is **deprecated**. Booking Service still uses it; new clients use `/api/v1/cars`.

Admin endpoints need a JWT from User Service with the role `Admin`
(`Authorization: Bearer <token>`): no token gives `401`, another role gives `403`.
Searching is open, so customers can look at cars before they log in.
The service-to-service endpoints are called by Booking Service without a user token.

## Concurrency

Reserving a car is one atomic `UPDATE ... WHERE Status = Available` in the database. If many
customers try to book the same car at the same time, exactly one wins and the rest get `409`.
Updates from admins use optimistic concurrency (PostgreSQL's `xmin` column), so two admins cannot
overwrite each other's changes without noticing.

## Events

Car Service does not publish or consume RabbitMQ events. It is called synchronously by Booking
Service, because a booking needs an immediate answer on whether the car is free.

## Data

Own PostgreSQL database `cardb` with a `cars` table: make, model, type, passenger capacity,
price per day, location and status (`Available`, `Reserved`, `RentedOut`, `InMaintenance`).
With `Database:SeedTestData = true` a set of test cars in København is added.

## Configuration

| Setting | Environment variable | Description |
|---|---|---|
| `ConnectionStrings:Default` | `ConnectionStrings__Default` | PostgreSQL connection string |
| `Jwt:Issuer`, `Audience`, `Key` | `Jwt__Key` … | Must match User Service. The key comes from `JWT_KEY` in `.env` |
| `Database:SeedTestData` | `Database__SeedTestData` | Add test data on startup |

## Run

With the whole system: `docker compose up -d --build` (service on `http://localhost:6002`,
through the gateway on `http://localhost:6010/api/v1/cars/...`).

Alone from Rider: `docker compose up -d car-db`, then run the project (`localhost:5434`).

## Database migrations

The schema is versioned with EF Core Migrations (`Migrations/`) and applied automatically at startup.
After a change to the model:

```
dotnet tool restore
dotnet tool run dotnet-ef migrations add <Name> --project CarRental.CarService
```

## Tests

```
dotnet test CarRental.CarService.Tests
```

The tests run against a real PostgreSQL in Docker (Testcontainers), so Docker Desktop must be running.
They cover search and filtering, recommendations, fleet management, and that only one of ten
customers can reserve the same car at the same time.

## CQRS, GraphQL, tombstone og AI

```
           REST /api/v1/cars (commands)            GraphQL /graphql (queries)
                     │                                       │
               CarService (write)                    CarQueryService (read)
                     │                                       │
          cars  (write model, tombstones) ──projector──▶ car_listings (read model)
                                                             │
                                          CarRecommendationService ──▶ Ollama
```

- **CQRS**: ændringer (opret/ret/slet/reservér/frigiv) går via REST og skriver til `cars`. Søgning læser fra den flade, indekserede read-model `car_listings`, som `CarListingProjector` opdaterer efter hver ændring (idempotent upsert) og genopbygger ved opstart. Søgetrafikken (langt den største) rammer altså en simpel tabel, og forretningsreglerne for reservation ligger kun på write-siden. `availability` læser bevidst write-modellen, fordi den skal være helt opdateret.
- **Tombstone**: `DELETE` sætter `IsDeleted`/`DeletedAt` i stedet for at slette rækken, så gamle bookinger stadig peger på en gyldig bil. Et globalt EF Core query filter skjuler slettede biler. `GET /api/v1/cars/deleted` (Admin) viser dem.
- **GraphQL** (`/graphql`, åben): `carsPage(location, type, maxPricePerDay, minPassengers, onlyAvailable, page, pageSize)` med sidevisning (`items`, `totalCount`, `totalPages`, `hasNextPage`, standard 12 pr. side, maks. 100), `carById(carId)` og `recommendCars(passengers, maxPricePerDay, wishes)`. Det gamle felt `cars` uden sidevisning er markeret `@deprecated`. Frontenden (`CarRental.Web/Pages/Cars`) bruger GraphQL, booking og betaling bruger REST.
- **AI (Ollama)**: kandidater forfiltreres i read-modellen (ledig, nok pladser, under maks-pris), sprogmodellen rangerer dem med en begrundelse, og svaret valideres mod kandidaternes id'er (beskytter mod hallucinationer og prompt injection). Er Ollama nede, langsom (`Ollama:TimeoutSeconds`) eller svarer forkert, returneres de billigste passende biler med `source: "Fallback"`.

```graphql
query {
  recommendCars(passengers: 5, maxPricePerDay: 900, wishes: "Familieferie med meget bagage") {
    source
    recommendations { reason car { carId displayName pricePerDay } }
  }
}
```
