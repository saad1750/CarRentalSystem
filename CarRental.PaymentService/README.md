# CarRental.PaymentService

Håndterer betaling af bookinger og refundering, når en booking annulleres.
Deltager i booking-sagaen: betalingsresultatet sendes som events, og refund er sagaens kompenserende handling.

| | |
|---|---|
| Database | PostgreSQL `paymentdb` (ejes kun af denne service) |
| REST API | `/api/v1/payments` (Swagger på `/swagger` i Development) |
| Beskeder | RabbitMQ, exchange `carrental.events` |
| Autentificering | JWT fra User Service (`[Authorize]` på alle endpoints) |
| Port | 6005 (docker-compose), 30005 (Kubernetes NodePort) |

## REST API

Alle endpoints kræver `Authorization: Bearer <jwt>` (hent token med `POST /api/auth/login` på User Service).
Uden gyldigt token svarer servicen `401 Unauthorized`.

| Metode | Route | Beskrivelse |
|---|---|---|
| POST | `/api/v1/payments` | Betal en booking. Body: `{ "bookingId": 5, "amount": 1197 }`. Header: `Idempotency-Key` (anbefalet). |
| GET | `/api/v1/payments/booking/{bookingId}` | Seneste betaling for en booking. En kunde kan kun se sine egne bookinger (tjekkes hos Booking Service; en andens booking giver `404`, Booking Service nede giver `503`). Admin/Employee kan se alle |
| GET | `/api/v1/payments?bookingId=1&bookingId=2` | Kun Admin/Employee: seneste betaling for flere bookinger på én gang (højst 100). Bruges af personalets overblik |

Før der trækkes penge, spørger servicen Booking Service (REST `GET /api/v1/bookings/{bookingId}` med kundens eget token), om bookingen tilhører kunden (JWT `sub`), og om beløbet er bookingens pris. Klientens beløb stoles der ikke på:

| Svar | Hvornår |
|---|---|
| `400 Bad Request` | Beløbet passer ikke med bookingens pris (eller er 0 eller derunder) |
| `404 Not Found` | Bookingen findes ikke blandt kundens bookinger |
| `503 Service Unavailable` | Booking Service svarer ikke – intet trækkes, prøv igen |

Adressen sættes med `Services:Booking` (docker-compose og Kubernetes: `http://booking-service:8080/`).

`/api/payment` er en forældet alias, der beholdes, indtil alle klienter bruger `/api/v1/payments`.

Statusværdier (`PaymentStatus`, sendes som tal): `0` Pending, `1` Succeeded, `2` Failed, `3` Refunded.

## Events (RabbitMQ)

| Retning | Routing key | Payload | Hvornår |
|---|---|---|---|
| Publicerer | `payment.succeeded` | `{ bookingId, paymentId, amount }` | Betaling godkendt → Booking Service bekræfter bookingen |
| Publicerer | `payment.failed` | `{ bookingId, paymentId, reason }` | Betaling afvist → Booking Service annullerer og frigiver bilen |
| Publicerer | `payment.refunded` | `{ bookingId, paymentId, refundedAmount }` | Refund gennemført |
| Lytter (kø `payment-service.booking-events`) | `booking.cancelled` | `{ bookingId, refundAmount }` | Booking annulleret → refund (saga-kompensation) |

Fejler behandlingen af en besked, sendes den til dead-letter-køen `carrental.dead-letter` i stedet for at gå tabt.

## Mønstre

**Idempotens – to lag**
1. `Idempotency-Key`: samme request sendt igen (dobbeltklik, retry efter timeout) giver samme betaling tilbage. Unikt index på `IdempotencyKey`.
2. Pr. booking: en booking kan aldrig have mere end én vellykket betaling. Unikt *filtreret* index på `BookingId WHERE Status = 'Succeeded'` – holder også ved samtidige requests.

**Saga – kompenserende handling**
Booking → betaling → bekræftelse styres med events (koreografi). Annulleres en betalt booking, refunderer Payment i stedet for en distribueret transaktion. Refund er én atomisk `UPDATE ... WHERE Status = 'Succeeded'`, så to samtidige refunds aldrig begge lykkes.

**Commutative message handlers**
Rækkefølgen af `booking.cancelled` og betalingen er ligegyldig for slutresultatet:
- betaling → annullering: betalingen refunderes
- annullering → betaling: annulleringen huskes i `cancelled_bookings`, og betalingen afvises ("Booking is cancelled.")
- begge på samme tid: betalingen opdager annulleringen efter den er gemt og refunderer med det samme

## Data

| Tabel | Indhold |
|---|---|
| `payments` | Betalinger: beløb, status, idempotency key, refund-beløb og tidspunkter |
| `cancelled_bookings` | Annullerede bookinger (én række pr. booking) – bruges til commutative håndtering |
| `__EFMigrationsHistory` | EF Core's versionering af skemaet |

Skemaet versioneres med **EF Core Migrations** (mappen `Migrations/`) og migreres automatisk ved opstart.

Ny ændring i modellen:
```powershell
dotnet ef migrations add NavnPåÆndringen --project CarRental.PaymentService
```

Betalingsgatewayen er simuleret (`SimulateGatewayCall`) – i produktion skiftes den til fx Stripe.

## Kør lokalt

```powershell
# hele systemet (fra repo-roden)
docker compose up -d --build
# Swagger: http://localhost:6005/swagger  (tryk "Authorize" og indsæt en JWT)

# Kubernetes (se kubernetes/README.md)
kubectl apply -R -f kubernetes
# Swagger: http://localhost:30005/swagger
```

Frontend: betalingssiden ligger i `CarRental.Web/Pages/Payment` (http://localhost:30020/Payment).

## Skalering og fejl

- Stateless: kan køre i flere pods. KEDA skalerer på CPU og på længden af køen `payment-service.booking-events` (1–4 pods, se `kubernetes/payment-service/scaledobject.yaml`).
- Flere pods deler køen (competing consumers). Det er sikkert, fordi handlerne er idempotente og commutative.
- RabbitMQ nede ved opstart: consumeren prøver igen hvert 5. sekund; servicen crasher ikke.
- Database ikke klar ved opstart: op til 10 genforsøg (`DatabaseInitializer`).

## Tests

`CarRental.PaymentService.Tests`:
- `PaymentApiIntegrationTests` – hele servicen over HTTP mod rigtig PostgreSQL og RabbitMQ (Testcontainers): betaling, idempotens, 401 uden/med ugyldigt token, og afvisning af forkert beløb (400), andres booking (404) og Booking Service nede (503), og at en kunde ikke kan slå en andens betaling op (404), mens en medarbejder kan. Booking Service erstattes af `FakeBookingClient`.
- `PaymentServiceTests` – unit tests (InMemory-database, fake RabbitMQ): betaling, idempotency key, opslag.
- `PaymentRefundIntegrationTests` – integrationstests mod rigtig PostgreSQL (Testcontainers, kræver Docker): refund, dobbelt refund, 10 samtidige refunds, commutative rækkefølge, samtidige requests med samme idempotency key. Kører de rigtige migrations.
