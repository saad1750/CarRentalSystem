# Car Rental System

Semester project in *Development of Large Systems*: a car rental system for a rental company in
Copenhagen, built as .NET 8 microservices. Customers search for cars by date, book and pay online
and can cancel; staff hand out and receive cars; an admin manages the fleet, prices and employees.

**Contents**

1. [Architecture](#architecture)
2. [Installation – development environment](#installation--development-environment)
3. [Installation – Kubernetes](#installation--kubernetes)
4. [Running the tests](#running-the-tests)
5. [API documentation](#api-documentation)
6. [Communication between services](#communication-between-services)
7. [Security](#security)
8. [Patterns and where to find them](#patterns-and-where-to-find-them)
9. [Codebase organisation](#codebase-organisation)
10. [CI/CD and versioning](#cicd-and-versioning)

---

## Architecture

```mermaid
flowchart LR
    browser([Browser]) --> web[Web<br/>Razor Pages]
    web --> gw[API Gateway<br/>YARP + JWT]
    google([Google<br/>OpenID Connect]) -.login.- web

    gw --> user[User Service]
    gw --> car[Car Service<br/>REST + GraphQL]
    gw --> booking[Booking Service]
    gw --> payment[Payment Service]

    booking -- REST: eligibility --> user
    booking -- REST: availability / reserve --> car
    payment -- REST: check amount --> booking
    car -- AI recommendations --> ollama[(Ollama LLM)]

    user --- udb[(userdb)]
    car --- cdb[(cardb)]
    booking --- bdb[(bookingdb)]
    payment --- pdb[(paymentdb)]

    booking <-- events --> mq{{RabbitMQ<br/>carrental.events}}
    payment <-- events --> mq
    mq -- booking.confirmed --> notification[Notification Service]
```

| Component | Responsibility | Own database | Port (Docker) | README |
|---|---|---|---|---|
| Web | Frontend (Razor Pages). Uses GraphQL for cars and REST for the rest, always through the gateway | – | 6020 | [CarRental.Web](CarRental.Web/README.md) |
| API Gateway | Single entry point for `/api/*` and `/graphql`, validates JWT | – | 6010 | [CarRental.ApiGateway](CarRental.ApiGateway/README.md) |
| User Service | Customers, employees, admins, login (JWT, Google), 21+/licence check | `userdb` | 6001 | [CarRental.UserService](CarRental.UserService/README.md) |
| Car Service | Fleet, prices, availability calendar, search (REST + GraphQL), AI recommendations | `cardb` | 6002 | [CarRental.CarService](CarRental.CarService/README.md) |
| Booking Service | Bookings, saga, cancellation, pickup/return, staff overview (CQRS) | `bookingdb` | 6003 | [CarRental.BookingService](CarRental.BookingService/README.md) |
| Payment Service | Payments, refunds, idempotency | `paymentdb` | 6005 | [CarRental.PaymentService](CarRental.PaymentService/README.md) |
| Notification Service | Receipt e-mail on `booking.confirmed`, sent over SMTP (caught by Mailpit in development). Serverless (KEDA ScaledJob) in Kubernetes | – (by design) | 6004 | [CarRental.NotificationService](CarRental.NotificationService/README.md) |
| CarRental.Shared | Shared DTOs, enums, event contracts (NuGet package) | – | – | – |

Each service owns its database. No service reads another service's database; ids from other
services (fx `Booking.CarId`) are plain columns without foreign keys.

More: Docker setup in [DOCKER.md](DOCKER.md), Kubernetes in [kubernetes/README.md](kubernetes/README.md),
development environment diagram in [docs/dev-environment.png](docs/dev-environment.png).

---

## Installation – development environment

Everything runs in Docker. This is the fastest way for a new group member to get the whole system
running with data.

### 1. Install (once per computer)

| Tool | Why |
|---|---|
| [Docker Desktop](https://www.docker.com/products/docker-desktop/) | Runs all services, databases, RabbitMQ and Ollama |
| [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) | Build and run tests (also needed when working in Rider/Visual Studio) |
| Git | Clone the repo |
| Rider or Visual Studio (optional) | Editing and debugging |

### 2. Clone and configure

```powershell
git clone https://github.com/saad1750/CarRentalSystem.git
cd CarRentalSystem
copy .env.example .env      # macOS/Linux: cp .env.example .env
```

`.env` holds passwords, ports and keys and is **git-ignored – never commit it**. The defaults work
out of the box. Optional: fill in `GOOGLE_CLIENT_ID` and `GOOGLE_CLIENT_SECRET` (ask the group) to
enable "Log ind med Google"; without them the button is simply hidden.

### 3. Start everything

```powershell
docker compose up -d --build
docker compose ps           # all containers "Up" / "healthy"
```

The first start takes a few minutes: images are built, and Ollama downloads the AI model (~1.3 GB).

### 4. How the databases are initialised

Nothing has to be created by hand. When a service starts it:

1. waits for its PostgreSQL container (healthcheck),
2. runs its **EF Core migrations** (`Data/DatabaseInitializer.cs` → `MigrateAsync`), which creates or
   updates the tables,
3. inserts **test data** if `SEED_TEST_DATA=true` (default) and the database is empty
   (`Data/*SeedData.cs`).

Data is kept in Docker volumes between restarts. To start over with fresh test data:

```powershell
docker compose down -v      # -v also deletes the databases
docker compose up -d --build
```

Adding a migration after changing a model – see "Database migrations" in each service's README:

```powershell
dotnet tool restore                                                   # once: installs dotnet-ef from dotnet-tools.json
dotnet ef migrations add AddSomething --project CarRental.CarService
```

### 5. Open the system

| What | URL |
|---|---|
| **Website** | http://localhost:6020 |
| API Gateway | http://localhost:6010/health |
| Swagger per service | http://localhost:6001/swagger (User) · 6002 (Car) · 6003 (Booking) · 6005 (Payment). Notification has no REST API – it only listens to RabbitMQ |
| GraphQL (Car Service, through the gateway) | http://localhost:6010/graphql |
| RabbitMQ management | http://localhost:15672 (user/password from `.env`) |
| Mailpit (all e-mails sent by the system) | http://localhost:8025 |
| Grafana (logs from all services, Loki) | http://localhost:6030 (admin / password from `.env`) → Dashboards → Car Rental |

**Test users** – all with the password `Test123!`:

| Role | E-mail | Use it to test |
|---|---|---|
| Customer | `lars@test.dk` | Normal customer: search, book, pay, cancel |
| Customer | `emil@test.dk` | Rejected: under 21 |
| Customer | `nanna@test.dk` | Rejected: expired driving licence |
| Employee | `employee@carrental.dk` | "Udlevering og aflevering", fleet (status only) |
| Admin | `admin@carrental.dk` | Everything + fleet, prices and employees |

All test data (12 users, 27 cars, 10 bookings and payments) is listed in [DOCKER.md](DOCKER.md#testdata).

### 6. Working on one service in Rider

Stop that service in Docker and run it from Rider against the rest:

```powershell
docker compose stop car-service
```

`appsettings.json` already points at the databases (host ports 5433–5436) and RabbitMQ
(`localhost:5672`) in Docker.

**Build order:** the services use `CarRental.Shared` as a NuGet package from the local folder
`local-nuget-feed/`. After a fresh clone, build it once before anything else:

```powershell
dotnet build CarRental.Shared
dotnet build CarRentalSystem.sln
```

---

## Installation – Kubernetes

The production-like environment runs on the Kubernetes cluster in Docker Desktop, with KEDA
autoscaling, a serverless Notification Service, Prometheus/Grafana monitoring and central logging with Loki. Short version:

1. Docker Desktop → Settings → Kubernetes → *Enable Kubernetes*.
2. Install metrics-server and KEDA once (commands in the Kubernetes README).
3. Deploy everything: `kubectl apply -R -f kubernetes`
4. Watch it start: `kubectl get pods -w`
5. Open the website at http://localhost:30020

Step-by-step guide, NodePorts, autoscaling and monitoring: **[kubernetes/README.md](kubernetes/README.md)**.

---

## Running the tests

Docker Desktop must be running – integration tests start real PostgreSQL and RabbitMQ containers
(Testcontainers).

```powershell
docker compose stop          # free resources for the test containers (optional, but faster)
dotnet test                  # all unit and integration tests
```

System tests run against the whole running system:

```powershell
docker compose up -d --build
dotnet test CarRental.System.Tests
```

| Level | What it tests | Where |
|---|---|---|
| Unit | Business rules with fakes / in-memory database | `*.Tests` projects |
| Integration | Services against real PostgreSQL/RabbitMQ (Testcontainers), GraphQL and REST endpoints | `*IntegrationTests.cs` |
| System | Booking → payment → confirmation → notification across all containers | `CarRental.System.Tests` |
| Security | JWT (401), roles (403), own data only, password rules, login throttling | Spread across the above |

---

## API documentation

| Type | Where |
|---|---|
| REST (OpenAPI/Swagger) | `/swagger` on each service (see the table above); endpoint tables in each service's README |
| GraphQL | Schema: [CarRental.CarService/schema.graphql](CarRental.CarService/schema.graphql); endpoint `/graphql` |
| Messaging (AsyncAPI) | [CarRental.BookingService/asyncapi.yaml](CarRental.BookingService/asyncapi.yaml) – all events, queues, payloads, producers and consumers |

All REST APIs are versioned under `/api/v1/...`.

---

## Communication between services

**Synchronous (REST)** – when the caller needs the answer before it can continue:

| From → to | Why |
|---|---|
| Booking → User | Is the customer 21+ with a licence valid for the whole rental period? And the customer's name and e-mail for the confirmation (with a service token) |
| Booking → Car | Is the car free in the period? Reserve / release it |
| Payment → Booking | Does the booking exist, belong to the customer, and is the amount right? |

**Asynchronous (RabbitMQ)** – topic exchange `carrental.events`, one durable queue per consumer,
failed messages go to `carrental.dead-letter`:

| Event | Producer | Consumer → effect |
|---|---|---|
| `payment.succeeded` | Payment | Booking → confirms the booking |
| `payment.failed` | Payment | Booking → marks it Failed and releases the car (saga compensation) |
| `booking.confirmed` | Booking | Notification → sends the receipt e-mail |
| `booking.cancelled` | Booking | Payment → refunds minus any cancellation fee |
| `payment.refunded` | Payment | (published for other consumers) |

If a consumer is down, its messages wait in its queue.

---

## Security

- **JWT** issued by User Service with the role (`Customer`, `Employee`, `Admin`); validated by the
  gateway and every service.
- **Google login** (OpenID Connect) – the frontend exchanges Google's ID token for our own JWT.
- **Service-to-service:** when there is no user (fx a booking is confirmed by a RabbitMQ event),
  Booking Service signs a short-lived JWT with the role `Service` to fetch the customer's e-mail.
- **Roles:** customers only see and cancel their own bookings; employees hand out/receive cars and set
  a car in/out of service; only admins change cars, prices and employees.
- **Passwords:** BCrypt; at least 8 characters, common passwords rejected; after 5 failed logins on
  the same e-mail, further attempts get `429` for 15 minutes.
- **Payment:** the server checks the amount against the booking, so the price cannot be changed in
  the browser.
- **Secrets** only in `.env` / Kubernetes Secret – never in git.

Details: [CarRental.UserService/README.md](CarRental.UserService/README.md#security).

---

## Patterns and where to find them

| Pattern | Where | Purpose |
|---|---|---|
| Database per service | All services | Independent deployment and scaling |
| API Gateway | `CarRental.ApiGateway` | One entry point, central JWT check |
| CQRS | Car Service (read model `car_listings`), Booking Service (`Queries/`) | Separate, fast read side |
| Saga (choreography) | Booking ↔ Payment via RabbitMQ | Booking is confirmed or compensated (car released) |
| Idempotency | Booking (`Idempotency-Key`), Payment | Double click / retry never creates two bookings or payments |
| Commutative handlers | Booking and Payment event handlers | Events can arrive in any order or twice |
| Snapshot | `Booking` stores the car and price at booking time | Later price changes don't change old bookings |
| Tombstone | Car removal (`IsDeleted`) | History is kept; the car just can't be booked |
| Optimistic concurrency | `Car.Version` (PostgreSQL `xmin`) | Two admins can't overwrite each other |
| Reservation calendar + lock | `car_reservations`, `pg_advisory_xact_lock` | No double booking, also with several Car Service instances |

---

## Codebase organisation

```
CarRental.<Name>Service/         one folder per microservice (own .sln, Dockerfile, README)
CarRental.<Name>Service.Tests/   tests for that service
CarRental.System.Tests/          system tests against the running system
CarRental.ApiGateway/            YARP gateway
CarRental.Web/                   frontend
CarRental.Shared/                shared contracts, published as a NuGet package
kubernetes/                      manifests (one folder per component)
monitoring/                      Grafana dashboard, Loki + Alloy (central logging)
docs/                            diagrams
docker-compose.yml, .env.example development environment
```

- **One `.sln` per service** so team members working on different services don't get merge conflicts
  in a shared solution file. `CarRentalSystem.sln` in the root contains everything.
- **`CarRental.Shared` is a versioned NuGet package** (built into `local-nuget-feed/`), not a project
  reference, so a change to Shared can't silently break another service – each service chooses which
  version it uses.

---

## CI/CD and versioning

GitHub Actions ([.github/workflows/docker-publish.yml](.github/workflows/docker-publish.yml)) on every
push and pull request to `main`:

1. build and run all tests,
2. CodeQL static analysis,
3. start the system with Docker Compose and run the system tests,
4. on push to `main`: build and push one image per service to
   `ghcr.io/saad1750/carrentalsystem/<service>` (`latest` and the commit SHA).

| What | How it is versioned |
|---|---|
| Source code | Git, feature branches and pull requests to `main` |
| Databases | EF Core migrations per service, applied automatically at startup |
| APIs | URL versioning (`/api/v1/...`) |
| Shared contracts | NuGet package version of `CarRental.Shared` |
| Container images | Tag per commit SHA + `latest` |
