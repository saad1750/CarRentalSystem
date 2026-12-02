# Payment Service

Handles simulated online payments for bookings and publishes the result as events, so the
Booking Service can confirm or fail the booking. Payment never calls Booking directly.

| | |
|---|---|
| Owner | Ali Hussain |
| Database | PostgreSQL `paymentdb` (owned only by this service) |
| Swagger in Docker | http://localhost:6005/swagger |
| Database port for local development | `localhost:5436` |
| Publishes | `payment.succeeded`, `payment.failed` |
| Consumes | – (refund as a saga compensation is planned) |

## Responsibilities

- Process a simulated payment for a booking.
- Make sure a booking is never paid twice, also when the same request is sent again.
- Publish the result to RabbitMQ, so the Booking Service can confirm the booking or release the car.
- Store every payment attempt (succeeded,
- failed, refunded) for history and support.

The payment gateway is simulated (`SimulateGatewayCall`). No real card data is processed or stored.

## REST API (v1)

| Method | Endpoint | Description |
|---|---|---|
| POST | `/api/v1/payments` | Pay for a booking. Body: `{ "bookingId": 1, "amount": 500 }`. Optional header `Idempotency-Key`. |
| GET | `/api/v1/payments/booking/{bookingId}` | Latest payment for a booking |

`/api/payment` still works but is **deprecated** and will be removed. Use `/api/v1/payments`.

All endpoints require login: send a JWT from User Service in the header
`Authorization: Bearer <token>`. Without a valid token the service answers `401 Unauthorized`.
The API Gateway forwards both `/api/payment/...` and `/api/v1/payments/...` to this service.

### Responses for `POST /api/v1/payments`

| Status | When |
|---|---|
| `401 Unauthorized` | No token, or the token is expired or not signed with our key |
| `200 OK` | The payment was processed, or the same request was already processed (the stored payment is returned) |
| `400 Bad Request` | `amount` is 0 or negative, or `Idempotency-Key` is longer than 100 characters |
| `422 Unprocessable Entity` | The `Idempotency-Key` was already used for a different booking or amount |

## Idempotency

Repeated requests never create a second payment or a second event. This is handled on two levels:

1. **`Idempotency-Key` header.** The client sends a unique value per payment attempt (for example a GUID).
   If the same key is sent again (double click, retry after a timeout), the stored payment is returned.
   The same key with a different booking or amount is rejected with `422`.
2. **One successful payment per booking.** Even with a new key, a booking that is already paid returns
   the existing payment.

Both rules are also enforced by unique indexes in the database
(`IX_payments_IdempotencyKey` and `IX_payments_BookingId_succeeded`), so two requests arriving at the
same time cannot both create a payment.

A failed payment is also stored under its key. To try again after a failure, the client sends a new key.

## Events (RabbitMQ)

All events go to the topic exchange `carrental.events`. Messages are persistent and sent with
publisher confirms. The event classes are defined in `CarRental.Shared`.

| Routing key | Event | Payload | Consumed by |
|---|---|---|---|
| `payment.succeeded` | `PaymentSucceededEvent` | `bookingId`, `paymentId`, `amount` | Booking Service: confirms the booking |
| `payment.failed` | `PaymentFailedEvent` | `bookingId`, `paymentId`, `reason` | Booking Service: fails the booking and releases the car |

## Data

Table `payments`: `Id`, `BookingId`, `Amount`, `Status` (`Pending`, `Succeeded`, `Failed`, `Refunded`),
`CreatedAt`, `ProcessedAt`, `FailureReason`, `IdempotencyKey`.

`BookingId` is a plain integer, not a foreign key: the booking lives in the Booking Service's database.

### Test data

When `Database:SeedTestData` is `true`, 10 payments are added on startup. Payment *n* belongs to booking *n*
in the Booking Service's test data: 6 succeeded, 2 refunded (bookings 4 and 6) and 2 failed (bookings 9 and 10).

## Configuration

| Setting | Environment variable | Description |
|---|---|---|
| `ConnectionStrings:Default` | `ConnectionStrings__Default` | PostgreSQL connection string |
| `RabbitMQ:Host`, `Port`, `Username`, `Password` | `RabbitMQ__Host` … | RabbitMQ connection |
| `Database:SeedTestData` | `Database__SeedTestData` | Add test data on startup |
| `Jwt:Issuer`, `Audience`, `Key` | `Jwt__Key` … | Must match User Service, so its tokens are accepted. The key is at least 32 characters and comes from `JWT_KEY` in `.env` |

In Docker the values come from `docker-compose.yml` and `.env`. When running from Rider,
`appsettings.json` points at the database and RabbitMQ in Docker (`localhost:5436` and `localhost:5672`).

## Run

**In Docker (whole system):**
```
docker compose up -d --build
```

**From Rider, with the rest of the system in Docker:**
```
docker compose stop payment-service
```
Then start `CarRental.PaymentService` from Rider (`CarRental.PaymentService.sln`).

## Database migrations

The schema is versioned with EF Core Migrations in `Migrations/`. On startup the service applies the
migrations the database does not have yet, so a model change never requires a database reset.

After changing the model (for example `Payment.cs` or `PaymentDbContext.cs`), create a new migration:
```
dotnet tool install --global dotnet-ef --version 8.0.11   # once
dotnet ef migrations add <Name> --project CarRental.PaymentService
```
The database does not need to be running to create a migration.

> A database created before migrations were introduced has no migration history and must be reset once:
> `docker compose down -v`.

## Tests

`CarRental.PaymentService.Tests` (NUnit, EF Core InMemory, fake event publisher):

```
dotnet test CarRental.PaymentService.Tests
```

| Test | Checks |
|---|---|
| `ProcessPayment_Succeeds_PublishesPaymentSucceededEvent` | A payment publishes exactly one `payment.succeeded` |
| `ProcessPayment_SameBookingTwice_ChargesOnlyOnce` | A booking is paid only once |
| `ProcessPayment_SameIdempotencyKeyTwice_ReturnsSamePaymentAndOneEvent` | Same key returns the same payment and no new event |
| `ProcessPayment_SameKeyDifferentAmount_IsRejected` | Same key with another amount is rejected |
| `ProcessPayment_SameKeyDifferentBooking_IsRejected` | Same key with another booking is rejected |
| `ProcessPayment_NewKeyForPaidBooking_ChargesOnlyOnce` | A new key does not pay a booking twice |
| … | See `PaymentServiceTests.cs` (11 tests in total) |

`PaymentApiIntegrationTests.cs` (12 tests) starts the whole service and calls it over HTTP against a real
PostgreSQL and RabbitMQ in Docker (Testcontainers), so Docker Desktop must be running. It checks that a payment
is saved in the database and published as `payment.succeeded`, the idempotency rules, the 400/404/422 answers,
and that requests without a valid JWT (missing, wrong key, expired) get `401`.

