# Booking Service

Creates and manages bookings, and runs the booking saga that ties a booking, the car and the
payment together.

## Responsibilities

- Create a booking for a car in a period, after checking the customer (User Service) and the car (Car Service)
- Keep a **snapshot** of the car and price at booking time, so later changes in Car Service do not change the booking
- Run the **saga**: a booking waits for payment, is confirmed when `payment.succeeded` arrives, and is
  given up (and the car released) if the payment fails or does not arrive in time
- Cancellation (free until 48 hours before start, otherwise a 25 % fee), pickup and return
- Closed on Sundays: a booking cannot start or end on a Sunday (`Services/OpeningHours.cs`). Pickup and return are at 10:00 Danish time, so the UTC date is the same day
- Booking history for a customer, a single booking, and an overview for staff (the **query side**, see CQRS)
- Store bookings in its own database (`bookingdb`)

## REST API (v1)

| Method | Endpoint | Access | Description |
|---|---|---|---|
| POST | `/api/v1/bookings` | Logged in | Create a booking. Body: `{ customerId, carId, startDate, endDate }`. Optional header `Idempotency-Key` |
| POST | `/api/v1/bookings/{bookingId}/cancel` | Logged in | Cancel a booking. A customer may only cancel their own bookings (`403` otherwise); Admin and Employee may cancel all |
| GET | `/api/v1/bookings/{bookingId}` | Logged in | One booking (own bookings only, staff: all) |
| GET | `/api/v1/bookings/history/{customerId}?page=&pageSize=` | Logged in | A customer's bookings, newest first, one page at a time (default 20, max 100) |
| GET | `/api/v1/bookings?status=&customerId=&carId=&from=&to=&view=&day=&search=&customerIds=&page=&pageSize=` | Admin, Employee | Overview with filters and pages (max 100 per page). `view` gives the staff page's tabs: `pickups` (on `day`, default today), `returns` (on `day`), `active` (car is out), `overdue`, `upcoming` (booked but not picked up yet, earliest first – used by the fleet page), `all`. `search` matches booking number or car; `customerIds` (repeatable) are customers the frontend found by name |
| GET | `/api/v1/bookings/summary?day=` | Admin, Employee | Number of bookings in each view (for the tabs on the staff page) |
| POST | `/api/v1/bookings/{bookingId}/confirm` | Admin, Employee | Confirm manually (normally done by the saga) |
| POST | `/api/v1/bookings/{bookingId}/pickup` | Admin, Employee | Register pickup |
| POST | `/api/v1/bookings/{bookingId}/return` | Admin, Employee | Register return |

All endpoints need a JWT from User Service (`Authorization: Bearer <token>`); without it the
answer is `401`. A customer may only create and see bookings for themselves (`403` otherwise);
admins and employees may act for any customer.

`/api/booking/...` still works but is **deprecated**. Use `/api/v1/bookings`.

Sending the same `POST` again with the same `Idempotency-Key` returns the same booking
(header `Idempotent-Replayed: true`) instead of creating a new one.

**Paging:** the history and the overview return one page at a time. The body is still a JSON
array (the v1 contract), and the headers `X-Total-Count`, `X-Page`, `X-Page-Size` and
`X-Total-Pages` tell how many bookings and pages there are in total.

## Events (RabbitMQ)

All events go through the topic exchange `carrental.events`. The full description is in
[`asyncapi.yaml`](asyncapi.yaml) (AsyncAPI 3.0).

| Direction | Routing key | What happens |
|---|---|---|
| Consumes | `payment.succeeded` | The booking becomes `Confirmed` |
| Consumes | `payment.failed` | The booking becomes `Failed` and the car is released |
| Publishes | `booking.confirmed` | Notification Service sends the confirmation to the customer |
| Publishes | `booking.cancelled` | Payment Service refunds the payment minus the cancellation fee (saga compensation) |

The payment handlers are **idempotent and commutative**: each payment event is stored in
`processed_payment_events`, so a duplicate is ignored, and a received payment always wins over a
failure, whatever order the two events arrive in.

## CQRS

Booking Service separates **commands** (change something) from **queries** (read something):

| | Command side | Query side |
|---|---|---|
| Code | `Services/IBookingService`, `Controllers/BookingController` | `Queries/IBookingQueries`, `Controllers/BookingQueriesController` |
| HTTP | `POST` only | `GET` only |
| Model | `Models/Booking` (write model, incl. internal saga fields) | `Queries/BookingView` (read model, only what clients need, with calculated fields like `durationInDays`, `refundAmount`, `canBeCancelled`) |
| Database access | EF Core with change tracking, transactions, idempotency and saga | EF Core `AsNoTracking`, never saves anything |

All endpoints answer with `BookingView`, so internal fields such as `carReleasePending` are not part of the API.

**Why here:** bookings are read far more often than they are changed (history, overview, the
frontend polling a booking's status while the saga runs), and the read and write needs are different.
Commands need business rules, idempotency, the saga and events. Queries need filters, paging and a
client-friendly shape. Keeping them apart keeps the command code small, and the query side can later
be scaled on its own, for example against a PostgreSQL read replica or with a cache, without touching
the command side.

**Trade-off:** both sides use the same database, so there is no separate read store to keep in sync
and no eventual consistency: a query always sees the latest saved command. A separate read database
(updated from events) would scale further but add delay and complexity that this system does not need.

## Saga and compensation

`BookingSagaWorker` runs in the background:

1. A booking that is still `Pending` after `Saga:PaymentTimeoutMinutes` is set to `Failed`, and the car is released.
2. If releasing the car failed because Car Service was down, it tries again until it succeeds.
3. If `booking.cancelled` could not be published because RabbitMQ was down, it publishes it again
   until it succeeds (`CancellationEventPending`), so a refund is never lost.

When a customer cancels, the car is released and `booking.cancelled` is published with the amount
to refund. Payment Service then refunds the payment and publishes `payment.refunded`.

So a booking can never hold a car forever.

## Data

Own PostgreSQL database `bookingdb`:

| Table | Content |
|---|---|
| `bookings` | The booking, its status, the snapshot of car and price, and saga fields |
| `processed_payment_events` | Payment events already handled (idempotency) |
| `idempotency_keys` | `Idempotency-Key` values already used for creating bookings |

`CustomerId` and `CarId` are plain values, not foreign keys, because users and cars live in other databases.

## Configuration

| Setting | Environment variable | Description |
|---|---|---|
| `ConnectionStrings:Default` | `ConnectionStrings__Default` | PostgreSQL connection string |
| `Services:CarService`, `Services:UserService` | `Services__CarService` … | Addresses of the services it calls |
| `RabbitMQ:Host`, `Port`, `Username`, `Password` | `RabbitMQ__Host` … | RabbitMQ connection |
| `Saga:PaymentTimeoutMinutes`, `CheckIntervalSeconds` | `Saga__PaymentTimeoutMinutes` … | Payment deadline and how often the saga checks |
| `Jwt:Issuer`, `Audience`, `Key` | `Jwt__Key` … | Must match User Service. The key comes from `JWT_KEY` in `.env` |
| `Database:SeedTestData` | `Database__SeedTestData` | Add test data on startup |

## Run

With the whole system: `docker compose up -d --build` (service on `http://localhost:6003`,
through the gateway on `http://localhost:6010/api/v1/bookings/...`).

Alone from Rider: `docker compose up -d booking-db rabbitmq user-service car-service`, then run the project.

## Database migrations

The schema is versioned with EF Core Migrations (`Migrations/`) and applied automatically at startup.
After a change to the model:

```
dotnet tool restore
dotnet tool run dotnet-ef migrations add <Name> --project CarRental.BookingService
```

## Tests

```
dotnet test CarRental.BookingService.Tests
```

The tests cover creating bookings (eligibility, availability, snapshot, idempotency), cancellation
rules, the saga timeout and compensation, and that payment events are idempotent and commutative.
