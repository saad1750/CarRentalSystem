# API Gateway

Single entry point for the frontend. Built with [YARP](https://microsoft.github.io/reverse-proxy/) (reverse proxy).
It contains no business logic, so it does not count as one of the five microservices.

## Responsibilities

- Route requests from the frontend to the right backend service
- Validate the JWT **before** a request reaches a protected service (same Issuer, Audience and Key as User Service)
- Block internal service-to-service endpoints from the outside
- One place for cross-cutting concerns (auth, later rate limiting/caching), so the services stay simple

## Routes

| Path | Service | Requires login |
|---|---|---|
| `/api/v1/auth/**` (`/api/auth/**` deprecated) | User Service | No (login/register) |
| `/api/v1/users/**` (`/api/user/**` deprecated) | User Service | Yes |
| `/api/v1/cars/**` (`/api/car/**` deprecated) | Car Service | No (search is open; admin endpoints are checked by Car Service) |
| `/graphql` | Car Service (GraphQL) | No |
| `/api/v1/bookings/**` (`/api/booking/**` deprecated) | Booking Service | Yes |
| `/api/v1/payments/**` (`/api/payment/**` deprecated) | Payment Service | Yes |
| `/health` | Gateway itself | No |

Routes and service addresses are configured in `appsettings.json` under `ReverseProxy`.
"Requires login" is the `authenticated` policy on the route: no or invalid token gives `401` from the gateway.
Role checks (Admin, Employee) are done by each service, since they own the business rules.

The GraphQL route keeps the original `Host` header (`RequestHeaderOriginalHost`), so the GraphQL IDE
(Banana Cake Pop) on `/graphql/` does not redirect to the internal service name.

### Blocked endpoints

These are only for Booking Service, which calls User and Car Service directly inside the network.
Through the gateway they return `404`:

- `GET /api/v1/users/{id}/eligibility`
- `POST /api/v1/cars/{id}/reserve`, `POST /api/v1/cars/{id}/release`
- and the same on the deprecated paths

## Configuration

| Setting | Description |
|---|---|
| `Jwt:Issuer`, `Jwt:Audience`, `Jwt:Key` | Must match User Service. Set `JWT_KEY` in `.env` |
| `ReverseProxy:Clusters:<service>:Destinations:d1:Address` | Address of each service. In Docker/Kubernetes: `http://<service>:8080` |

## Run

| Environment | URL |
|---|---|
| Docker Compose | http://localhost:6010 |
| Kubernetes | http://localhost:30010 |

```bash
curl http://localhost:6010/health
curl -X POST http://localhost:6010/api/v1/auth/login -H "Content-Type: application/json" \
     -d '{"email":"lars@test.dk","password":"Test123!"}'
```

## Scaling

The gateway is stateless (the JWT carries the user), so it can run as many replicas as needed
behind a Kubernetes Service. See `kubernetes/api-gateway/`.
