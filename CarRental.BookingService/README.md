# Booking Service

Creates and manages bookings, and runs the booking saga that ties a booking, the car and the
payment together.

## Responsibilities

- Create a booking for a car in a period, after checking the customer (User Service) and the car (Car Service)
- Keep a **snapshot** of the car and price at booking time, so later changes in Car Service do not change the booking
- Run the **saga**: a booking waits for payment, is confirmed when `payment.succeeded` arrives, and is
  given up (and the car released) if the payment fails or does not arrive in time
- Cancellation (free until 48 hours before start, otherwise a 25 % fee), pickup and return
- Booking history for a customer
- Store bookings in its own database (`bookingdb`)

## REST API (v1)

| Method | Endpoint | Access | Description |
|---|---|---|---|
| POST | `/api/v1/bookings` | Logged in | Create a booking. Body: `{ customerId, carId, startDate, endDate }`. Optional header `Idempotency-Key` |
| POST | `/api/v1/bookings/{bookingId}/cancel` | Logged in | Cancel a booking. A customer may only cancel their own bookings (`403` otherwise); Admin and Employee may cancel all |
| GET | `/api/v1/bookings/history/{customerId}` | Logged in | A customer's bookings |
| GET | `/api/v1/bookings?view=&search=&customerId=&date=&page=&pageSize=` | Admin, Employee | Staff overview with paging. `view`: `pickups` (today), `returns` (today), `active` (car is out), `overdue`, `all`. `search` matches booking number or car. `pageSize` max 100. Total in the `X-Total-Count` header |
| GET | `/api/v1/bookings/summary?date=` | Admin, Employee | Number of bookings in each view (for the tabs on the staff page) |
| POST | `/api/v1/bookings/{bookingId}/confirm` | Admin, Employee | Confirm manually (normally done by the saga) |
| POST | `/api/v1/bookings/{bookingId}/pickup` | Admin, Employee | Register pickup |
| POST | `/api/v1/bookings/{bookingId}/return` | Admin, Employee | Register return |

All endpoints need a JWT from User Service (`Authorization: Bearer <token>`); without it the
answer is `401`. A customer may only create and see bookings for themselves (`403` otherwise);
admins and employees may act for any customer.

`/api/booking/...` still works but is **deprecated**. Use `/api/v1/bookings`.

Sending the same `POST` again with the same `Idempotency-Key` returns the same booking
(header `Idempotent-Replayed: true`) instead of creating a new one.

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

## Saga and compensation

`BookingSagaWorker` runs in the background:

1. A booking that is still `Pending` after `Saga:PaymentTimeoutMinutes` is set to `Failed`, and the car is released.
2. If releasing the car failed because Car Service was down, it tries again until it succeeds.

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
