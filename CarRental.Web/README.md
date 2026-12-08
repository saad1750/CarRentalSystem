# Web (frontend)

ASP.NET Core Razor Pages frontend for customers, staff and admins. It does not count as a microservice.
All calls go through the [API Gateway](../CarRental.ApiGateway/README.md) and use **both REST and GraphQL**
against several backend services.

## Pages

| Page | Who | What it does | API |
|---|---|---|---|
| `/` | Everyone | Front page with links depending on role | – |
| `/Account/Login` | Everyone | Log in with email/password or **Google** (OpenID Connect) | REST → User Service |
| `/Account/Register` | Everyone | Create a customer account (logged in right away) | REST → User Service |
| `/Account/Profile` | Logged in | Profile; customers see age, licence and whether they may rent, and can fill in / edit birth date and licence. New Google customers are sent here after login (`?complete=true`) | REST → User Service |
| `/Cars` | Everyone | Search available cars (location, type, price, seats) and get **AI recommendations** | **GraphQL** → Car Service |
| `/Bookings/Create?carId=` | Customer | Book a car. Sends an `Idempotency-Key`, so a double click gives one booking | REST → Booking Service, Car Service |
| `/Payment?bookingId=&amount=` | Logged in | Pay for a booking (idempotent) and see payment status | REST → Payment Service |
| `/Bookings` | Customer | My bookings: history, pay, cancel (a paid booking is refunded via the saga) | REST → Booking Service |
| `/Bookings/Receipt?bookingId=` | Customer | Receipt for a paid booking. Can be printed or saved as PDF with the browser's print | REST → Booking Service, Payment Service |
| `/Customers` | Admin, Employee | Customer list, a customer's bookings, confirm / pick-up / return / cancel | REST → User Service, Booking Service |
| `/Admin/Cars` | Admin, Employee | Fleet: list all cars (also reserved, rented out and in maintenance). Only Admin can add, edit and remove (tombstone) | **GraphQL** + REST → Car Service |
| `/Admin/Users` | Admin | List admins and employees, create a new admin or employee | REST → User Service |

The menu only shows the pages the user's role can use, and the pages are protected with
`[Authorize(Roles = ...)]` as well.

A customer whose profile is missing birth date or licence (a new Google customer) gets a
`profile_complete=false` claim in the login cookie. The layout then shows an "Udfyld profil"
banner until the profile is filled in.

### A full workflow across services

1. `/Cars` – search with GraphQL (Car Service, CQRS read model)
2. `/Bookings/Create` – REST: Booking Service checks the customer (User Service) and reserves the car (Car Service)
3. `/Payment` – REST: Payment Service charges and publishes `payment.succeeded` → booking is confirmed (RabbitMQ)
4. `/Bookings` – cancel → `booking.cancelled` → Payment Service refunds (`payment.refunded`)
5. `/Customers` – employee registers pick-up and return of the car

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
| `Services/AuthApiClient.cs` | REST: login, Google login and register |
| `Services/CarGraphQLClient.cs` | GraphQL: `cars` and `recommendCars` |
| `Services/CarApiClient.cs` | REST: one car and admin add/edit/remove; GraphQL: the whole fleet for admin |
| `Services/BookingApiClient.cs` | REST: create, cancel, history and staff actions (confirm, pick-up, return) |
| `Services/PaymentApiClient.cs` | REST: payments |
| `Services/UserApiClient.cs` | REST: profile and customer list |
| `Services/ApiModels.cs` | Shared records, error handling and Danish labels (car types, statuses, prices) |

## Car pictures

`wwwroot/img/cars/photos/` holds photos. For each car the page tries, in this order:

1. `<make>-<model>.jpg`, e.g. `bmw-5-series.jpg`
2. `type-<type>.jpg`, e.g. `type-luxury.jpg`
3. the drawing for the car type, e.g. `wwwroot/img/cars/luxury.svg`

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

Test users (password `Test123!`): `lars@test.dk` / `mette@test.dk` (customer), `employee@carrental.dk` (employee),
`admin@carrental.dk` (admin).
