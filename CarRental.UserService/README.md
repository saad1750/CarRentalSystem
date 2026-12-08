# User Service

Handles customers, staff and login for the Car Rental System. It is the only service that
issues JWT tokens; all other services and the API Gateway validate them.

## Responsibilities

- Register customers and log users in (email + password, or Google login)
- Issue JWT tokens with the user's role: `Customer`, `Employee` or `Admin`
- Store users in its own database (`userdb`)
- Check if a customer may rent a car: at least 21 years old and a valid driver's licence
  (called by Booking Service)

## REST API

| Method | Endpoint | Access | Description |
|---|---|---|---|
| POST | `/api/v1/auth/register` | Anonymous | Register a customer. Returns a JWT so the customer is logged in straight away |
| POST | `/api/v1/auth/login` | Anonymous | Log in with email and password. Returns `{ token, expiresAt, user }`. `user.profileComplete` is false for a customer without birth date/licence |
| POST | `/api/v1/auth/google` | Anonymous | Log in with a Google ID token (OAuth / OpenID Connect). Creates the customer the first time |
| GET | `/api/v1/auth/me` | Logged in | The current user |
| GET | `/api/v1/users` | Admin, Employee | All customers |
| GET | `/api/v1/users/{customerId}` | Logged in | One customer. A customer may only see themselves |
| PUT | `/api/v1/users/{customerId}/profile` | Logged in | Fill in / edit name, birth date and licence. A customer may only edit themselves; staff may edit all customers |
| GET | `/api/v1/users/employees` | Admin | All employees |
| POST | `/api/v1/users/employees` | Admin | Create an employee. Body: `{ fullName, email, password, assignedLocation? }`. The role is always Employee and cannot be chosen by the client; an admin cannot be created through the API (the admin exists from the start). `409` if the email is taken |
| PUT | `/api/v1/users/employees/{employeeId}` | Admin | Edit an employee (name, email, location). `password` is optional – empty keeps the current one. `404` if not an employee, `409` if the email is taken |
| DELETE | `/api/v1/users/employees/{employeeId}` | Admin | Delete an employee. Only employees can be deleted here – never the admin or customers. An already issued JWT stays valid until it expires |
| GET | `/api/v1/users/{customerId}/eligibility?validUntil=` | Service-to-service | 21+ and valid licence. `validUntil` (optional) is the rental end date: the licence must be valid until the car is returned. Called by Booking Service without a user token |
| GET | `/api/v1/users/{customerId}/contact` | Service | Customer's name and e-mail for the confirmation e-mail. Only a **service token** (role `Service`, made by Booking Service with the shared JWT key) is accepted, because it is personal data. Blocked in the API Gateway |

Send the token as `Authorization: Bearer <token>`. In Swagger (Development) use the
**Authorize** button. Through the API Gateway the routes are the same (`/api/v1/auth/...`, `/api/v1/users/...`).

**Versioning:** the routes are versioned with `/api/v1/...`. The old unversioned routes (`/api/auth/...`, `/api/user/...`) still work but are deprecated, so existing clients do not break. A breaking change would get `/api/v2/...` next to v1.

## Security

- Passwords are stored as BCrypt hashes, never in plain text. Old SHA-256 hashes still work
  and are upgraded to BCrypt at the next login.
- Email is unique and compared case-insensitively.
- Tokens are signed with HMAC-SHA256. The key (`Jwt:Key`) must be at least 32 characters and is
  shared with the services that validate tokens.
- Google login only accepts tokens issued for our own Google client id with a verified email.
- Password rules (checked by the service, not only the frontend — see `Services/UserValidation.cs`):
  at least 8 and at most 64 characters, not a common password (e.g. `12345678`, `password`),
  not the same character repeated, and must not contain the user's email. Length over composition
  rules, as recommended by NIST SP 800-63B. Violations return `400` with a Danish message.
- Driving licence number must be a Danish licence number: 8 digits, optionally with `DK` in front
  (`12345678`, `DK12345678`, `DK-12345678`). It is always stored as `DK-12345678`.
- Brute-force protection: after 5 failed logins for the same email within 15 minutes, further
  login attempts for that email get `429 Too Many Requests` with a `Retry-After` header until the
  window has passed (`Services/LoginThrottle.cs`). The count is per email, not per IP, because all
  requests reach the service through the gateway. It is kept in memory per pod; with several pods
  it should move to a shared store (e.g. Redis).

## Events

User Service does not publish or consume RabbitMQ events.

## Data

Own PostgreSQL database `userdb`. One `users` table holds all three user types
(`Customer`, `Employee`, `Admin`) with a role column. Email has a unique index.

### Test data

With `Database:SeedTestData = true`, 10 customers, 1 admin and 1 employee are added. All have the
password `Test123!`.

| Email | Role | Note |
|---|---|---|
| `lars@test.dk` … `ida@test.dk` | Customer | Customers 1–8, eligible to rent |
| `emil@test.dk` | Customer | Customer 9, under 21 |
| `nanna@test.dk` | Customer | Customer 10, expired licence |
| `admin@carrental.dk` | Admin | |
| `employee@carrental.dk` | Employee | |

## Configuration

| Setting | Environment variable | Description |
|---|---|---|
| `ConnectionStrings:Default` | `ConnectionStrings__Default` | PostgreSQL connection string |
| `Jwt:Issuer`, `Audience`, `Key`, `ExpiresMinutes` | `Jwt__Key` … | Token settings. The key comes from `JWT_KEY` in `.env` |
| `Google:ClientId` | `Google__ClientId` | Google OAuth client id. Empty = Google login is off |
| `Database:SeedTestData` | `Database__SeedTestData` | Add test data on startup |

## Run

With the whole system: `docker compose up -d --build` (service on `http://localhost:6001`,
through the gateway on `http://localhost:6010`).

Alone from Rider: start `user-db` first (`docker compose up -d user-db`), then run the project.
`appsettings.json` points at `localhost:5433`.

## Database migrations

The schema is versioned with EF Core Migrations (`Migrations/`) and applied automatically at startup.
After a change to the model:

```
dotnet tool restore
dotnet tool run dotnet-ef migrations add <Name> --project CarRental.UserService
```

## Tests

```
dotnet test CarRental.UserService.Tests
```

`UserServiceTests` cover registration, login, BCrypt hashing, Google login and the 21+/licence rules.
`PasswordAndLicenceTests` cover the password rules, the licence number format and the login throttle.
`JwtTokenServiceTests` check that issued tokens are valid and that tokens signed with another key,
or a too short key, are rejected.
