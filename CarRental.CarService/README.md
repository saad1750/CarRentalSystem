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
| GET | `/api/v1/cars/search?location=&type=&startDate=&endDate=&page=&pageSize=` | Anonymous | Search for available cars, one page at a time (default 20, max 100). With `startDate` and `endDate`, cars that are reserved in an overlapping period are left out. The body is a JSON array; the headers `X-Total-Count`, `X-Page`, `X-Page-Size` and `X-Total-Pages` tell how many there are in total |
| GET | `/api/v1/cars/recommendations?passengers=&maxPrice=` | Anonymous | Cars with enough seats under the price, cheapest first |
| POST | `/api/v1/cars/availability` | Service-to-service | Is the car free in the period, and what does it cost |
| POST | `/api/v1/cars/{carId}/reserve` | Service-to-service | Reserve the car for a period. Body: `{ startDate, endDate }`. `409 Conflict` if the period overlaps another reservation |
| POST | `/api/v1/cars/{carId}/release` | Service-to-service | Remove the reservation for a period (cancellation, failed payment or return). Body: `{ startDate, endDate }` |
| POST | `/api/v1/cars` | Admin | Add a car |
| PUT | `/api/v1/cars/{carId}` | Admin | Update a car |
| PUT | `/api/v1/cars/{carId}/status` | Admin, Employee | Set the operational status: `{ "status": "Available" }` (in service) or `{ "status": "InMaintenance" }` (workshop, cannot be booked). Used by staff when a car comes back damaged. Other statuses give `400` |
| DELETE | `/api/v1/cars/{carId}` | Admin | Remove a car |

`/api/car/...` still works but is **deprecated**. Booking Service still uses it; new clients use `/api/v1/cars`.

Admin endpoints need a JWT from User Service with the role `Admin`
(`Authorization: Bearer <token>`): no token gives `401`, another role gives `403`.
Searching is open, so customers can look at cars before they log in.
The service-to-service endpoints are called by Booking Service without a user token.

## Concurrency

A car has a calendar of reservations (`car_reservations`: car, start, end). A car booked in
February can still be booked in March; only overlapping periods are refused. Reserving runs in one
transaction that first takes a PostgreSQL advisory lock for that car (`pg_advisory_xact_lock(carId)`),
then checks for an overlapping reservation and inserts the new one. If many customers try to book the
same car for the same period at the same time, exactly one wins and the rest get `409`. The lock is
in the database, so this also holds with several instances of Car Service, and different cars never
wait for each other.
Updates from admins use optimistic concurrency (PostgreSQL's `xmin` column), so two admins cannot
overwrite each other's changes without noticing.

## Events

Car Service does not publish or consume RabbitMQ events. It is called synchronously by Booking
Service, because a booking needs an immediate answer on whether the car is free.

## Data

Own PostgreSQL database `cardb` with a `cars` table: make, model, type, passenger capacity,
price per day, location and operational status (`Available`, `InMaintenance`, plus the older
`Reserved`/`RentedOut`, which an admin can still set by hand), and a `car_reservations` table with
the reserved periods. Whether a car is free on certain dates comes from the reservations, not the status.
With `Database:SeedTestData = true` 27 test cars in København (all five car types, ids 1–27) are added.
Cars whose id is missing are inserted on every startup, so an existing database also gets new test cars.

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
                                          CachedCarRecommendationService (IMemoryCache)
                                                             │
                                          CarRecommendationService ──▶ Ollama
```

- **CQRS**: ændringer (opret/ret/slet/reservér/frigiv) går via REST og skriver til `cars`. Søgning læser fra den flade, indekserede read-model `car_listings`, som `CarListingProjector` opdaterer efter hver ændring (idempotent upsert) og genopbygger ved opstart. Søgetrafikken (langt den største) rammer altså en simpel tabel, og forretningsreglerne for reservation ligger kun på write-siden. `availability` læser bevidst write-modellen, fordi den skal være helt opdateret.
- **Tombstone**: `DELETE` sætter `IsDeleted`/`DeletedAt` i stedet for at slette rækken, så gamle bookinger stadig peger på en gyldig bil. Et globalt EF Core query filter skjuler slettede biler. `GET /api/v1/cars/deleted` (Admin) viser dem.
- **GraphQL** (`/graphql`, åben): `carsPage(location, type, maxPricePerDay, minPassengers, onlyAvailable, page, pageSize, from, to)` med sidevisning (`items`, `totalCount`, `totalPages`, `hasNextPage`, standard 12 pr. side, maks. 100). Med `from`/`to` vises kun biler uden reservation i perioden. `carById(carId)` og `recommendCars(passengers, maxPricePerDay, wishes)`. Det gamle felt `cars` uden sidevisning er markeret `@deprecated`. Frontenden (`CarRental.Web/Pages/Cars`) bruger GraphQL, booking og betaling bruger REST.
- **AI (Ollama)**: kandidater forfiltreres i read-modellen (ledig, nok pladser, under maks-pris), sprogmodellen rangerer dem med en begrundelse, og svaret valideres mod kandidaternes id'er (beskytter mod hallucinationer og prompt injection). Er Ollama nede, langsom (`Ollama:TimeoutSeconds`) eller svarer forkert, returneres de billigste passende biler med `source: "Fallback"`.
- **Caching (IMemoryCache)**: `CachedCarRecommendationService` ligger foran AI'en (Cache-Aside). Svar fra sprogmodellen gemmes i hukommelsen i 10 minutter under en nøgle af passagerer, maks-pris og en hash af ønskerne, så samme spørgsmål svarer med det samme i stedet for efter flere sekunder (`source: "AI (cached)"`). Kun bil-id'er og begrundelser caches, aldrig pris eller ledighed: ved et cache-hit slås bilerne op igen i read-modellen, så bookede eller for dyre biler fjernes. Fallback-svar caches ikke. Cachen er lokal pr. pod; et cache-miss koster kun et ekstra kald til Ollama, så en fælles cache som Redis er ikke nødvendig.

```graphql
query {
  recommendCars(passengers: 5, maxPricePerDay: 900, wishes: "Familieferie med meget bagage") {
    source
    recommendations { reason car { carId displayName pricePerDay } }
  }
}
```
