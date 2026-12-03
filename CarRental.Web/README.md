# Web (frontend)

ASP.NET Core Razor Pages frontend for customers. It does not count as a microservice.
All calls go through the [API Gateway](../CarRental.ApiGateway/README.md) and use **both REST and GraphQL**
against several backend services.

## Pages

| Page | What it does | API |
|---|---|---|
| `/` | Front page | – |
| `/Account/Login` | Log in with email/password or **Google** (OpenID Connect) | REST → User Service |
| `/Cars` | Search available cars (location, type, price, seats) and get **AI recommendations** | **GraphQL** → Car Service |
| `/Bookings/Create?carId=` | Book a car. Sends an `Idempotency-Key`, so a double click gives one booking | REST → Booking Service |
| `/Payment?bookingId=&amount=` | Pay for a booking (idempotent) and see payment status | REST → Payment Service |
| `/Bookings` | My bookings: history, pay, cancel (a paid booking is refunded via the saga) | REST → Booking Service |

### A full workflow across services

1. `/Cars` – search with GraphQL (Car Service, CQRS read model)
2. `/Bookings/Create` – REST: Booking Service checks the customer (User Service) and reserves the car (Car Service)
3. `/Payment` – REST: Payment Service charges and publishes `payment.succeeded` → booking is confirmed (RabbitMQ)
4. `/Bookings` – cancel → `booking.cancelled` → Payment Service refunds (`payment.refunded`)

## Authentication

- After login the frontend stores the **JWT from User Service in an HttpOnly cookie** (`carrental.auth`).
- `BearerTokenHandler` adds the JWT as `Authorization: Bearer` on REST calls to the gateway.
- **Google login** (OAuth 2.0 / OpenID Connect): Google's ID token is exchanged for our own JWT at
  `POST /api/v1/auth/google`, so the user gets a role and customer id from our system.
  Google login is only enabled when `Authentication:Google:ClientId` is set.

## Code structure

| Folder | Content |
|---|---|
| `Pages/` | Razor Pages (one folder per area) |
| `Services/AuthApiClient.cs` | REST: login and Google login |
| `Services/CarGraphQLClient.cs` | GraphQL: `cars` and `recommendCars` |
| `Services/BookingApiClient.cs` | REST: create, cancel and history |
| `Services/PaymentApiClient.cs` | REST: payments |

## Configuration

| Setting | Description |
|---|---|
| `Services:Gateway` | Address of the API Gateway (Docker/Kubernetes: `http://api-gateway:8080`) |
| `Authentication:Google:ClientId` / `ClientSecret` | Optional. Set via user-secrets, `.env` or the `google-oauth` Kubernetes secret – never in git. Redirect URI: `/signin-google` |

## Run

| Environment | URL |
|---|---|
| Docker Compose | http://localhost:6020 |
| Kubernetes | http://localhost:30020 |

Test users: `lars@test.dk` / `Test123!` (customer), `admin@carrental.dk` / `Test123!` (admin).
