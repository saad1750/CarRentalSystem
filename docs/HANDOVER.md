# Overlevering – CarRentalSystem (Development of Large Systems)

Skrevet 10.12.2026 til den/det værktøj (fx GitHub Copilot), der arbejder videre på projektet.
Læs hele filen før du ændrer noget. Svar brugeren (Ali) på **dansk**.

---

## 1. Opgaven (kort version af opgavebeskrivelsen)

Eksamensprojekt i *Development of Large Systems*: et distribueret system til store IT-systemer.
Gruppen har valgt **biludlejning**. Krav:

**Overordnet**
- Mindst **5 microservices** (separate backend-apps). Gateway, databaser, broker og frontend tæller ikke.
- **Frontend-klient** (tæller ikke som microservice).
- **AI-integration** via et veldefineret API, brugt i mindst én backend-service som del af et rigtigt workflow
  (må simuleres lokalt med Ollama).
- **Udvikling** med docker-compose, **"produktion"** simuleret i lokal Kubernetes. Cloud-deployment beskrives kun i rapporten.
- Git/GitHub monorepo, hvor hver studerendes bidrag kan ses i historikken. CI/CD med automatiske tests.

**1. Kommunikation**
- Services taler primært **asynkront via message queues**.
- Backend eksponerer **REST og GraphQL** (mindst én af hver). Frontenden bruger **begge** og flere services.
- **JWT** + mindst én **tredjeparts-login via OAuth/OIDC** (Google).
- AI-service via API i forretningslogikken.

**2. Arkitektur og patterns**
- Hver service kan deployes selvstændigt og **ejer sin egen database**.
- **CQRS** (begrundet), **immutable data** (tombstone og/eller snapshot), **idempotente operationer**,
  **commutative message handlers**, **saga** med kompenserende handlinger.

**3. Cloud-native og drift**
- **Logging og monitoring egnet til distribuerede systemer.**
- Containere, klar deployment-arkitektur, CI/CD med unit-, integrations- og system-tests.
- **Serverless** til mindst én isoleret opgave (fx KEDA ScaledJob).

**4. Versionering**: Git, databasemigrationer, API-versionering for REST.

**5. Test**
- Unit tests i hver service; integrationstests af REST/GraphQL, message queue og database.
- Mindst én **system-level cooperation test**, der starter services (containere) og tester samarbejdet via messaging.
- Sikkerhedstests (authentication/authorization). **Statisk analyse** i CI. Alle tests i CI, og fejl stopper pipelinen.

**6. Dokumentation**
- README for monorepo og hver service, Swagger for alle REST-API'er, GraphQL-skema,
  **AsyncAPI** for al messaging, arkitekturdiagrammer, beskrivelse af kommunikation og patterns.
- Kort installationsvejledning (onboarding af nyt gruppemedlem).

### Aflevering (WISEflow)
Rapport + link til GitHub-monorepo (READMEs, Swagger) + installationsvejledning.

### Krævet rapportstruktur
Forside (titel, alle navne, dato), figurliste, bilagsliste, indholdsfortegnelse, derefter:
1. **Introduktion**: 1.1 problembeskrivelse, 1.2 funktionelle og ikke-funktionelle krav, 1.3 valg af teknologi
2. **Systemarkitektur**: 2.1 microservice-arkitektur + **diagram over hele systemet**,
   2.2 **beskrivelse af hver microservice** (formål, API'er, events, data/ejerskab, forretningslogik, skalering/fejl – *ikke* kode),
   2.3 kommunikation mellem services,
   2.4 patterns: 2.4.1 CQRS, 2.4.2 tombstone/snapshot, 2.4.3 idempotens, 2.4.4 commutative handlers, 2.4.5 saga, 2.4.6 caching, …
3. **Miljøer**: 3.1 docker-compose (+ diagram), 3.2 Kubernetes (+ diagram): 3.2.1 teknologier, 3.2.2 CI/CD (+ diagram),
   3.2.3 **monitoring og logging**, 3.2.4 autoscaling; 3.3 **cloud-deployment-plan** (diagram, udbyder, pris, skalering,
   tilgængelighed, sikkerhed, release, trade-offs)
4. **Test**: strategi, unit, integration, system-level cooperation, sikkerhed, statisk analyse, CI, begrænsninger
5. **Projektstyring**: metoder, versioneringsstrategi (kode, DB, API), dokumentationsstrategi
6. **Diskussion**: fordele/udfordringer ved distribuerede systemer, pros/cons af patterns, skalering, forbedringer
7. **Refleksion** (hvad var svært, fejl der blev rettet, hvad lærte vi om databaser i praksis)
8. **Konklusion**, 9. **Referencer** (officiel dokumentation/litteratur, APA/IEEE/Harvard), 10. **Bilag**

---

## 2. Gruppe og fordeling

| Person | Ansvar |
|---|---|
| **Ali H Hussain (Alh004 / Alihussa2)** – brugeren | **PaymentService**: idempotent betaling, refund som kompensation i sagaen, betalingsside i frontend, **Kubernetes for alle services, autoscaling (KEDA), logging/monitoring (Prometheus, Grafana, Loki)**. Rapport: **2.2 PaymentService + kapitel 3** |
| Lille Ali | CarService |
| Dani (Daniyal) | BookingService (saga, snapshot, CQRS i booking) |
| Abdi | UserService, ApiGateway, Web/frontend, Google-login |
| Saad (Saadd11 / saad1750, repo-ejer) | NotificationService (KEDA ScaledJob, e-mail via Mailpit), CI, systemtest |

Ali har også lavet: GraphQL, CQRS-read-model, tombstone og AI (Ollama) i CarService, sider til biler/bookinger,
API-versionering i UserService, READMEs for Gateway og Web, Loki-logging (se afsnit 4).

---

## 3. Systemet

- **Stack**: .NET 8 / ASP.NET Core, EF Core 8 + PostgreSQL (én DB pr. service), RabbitMQ (topic exchange `carrental.events` + DLX),
  YARP API Gateway, Razor Pages frontend, HotChocolate (GraphQL), Ollama (`llama3.2:1b`), Docker, Kubernetes (Docker Desktop, kubeadm),
  KEDA, Prometheus + Grafana + Loki + Alloy, GitHub Actions (test, CodeQL, system-test, docker build/push til ghcr.io).
- **Services**: User, Car, Booking, Payment, Notification (+ ApiGateway og Web).
- **Porte**

| | Docker Compose | Kubernetes (NodePort) |
|---|---|---|
| Frontend (Web) | 6020 | 30020 |
| API Gateway (+ `/graphql`) | 6010 | 30010 |
| User / Car / Booking / Payment | 6001 / 6002 / 6003 / 6005 | 30001 / 30002 / 30003 / 30005 |
| RabbitMQ UI | 15672 | 31672 |
| Grafana | – | `kubectl port-forward svc/monitoring-grafana -n monitoring 3000:80` |

- **Testbrugere** (alle med `Test123!`): `lars@test.dk` (kunde), `admin@carrental.dk`, `employee@carrental.dk`.
  `emil@test.dk` (under 21) og `nanna@test.dk` (udløbet kørekort) afvises bevidst ved booking.
- Dokumentation: `README.md` (rod), README i hver service, `DOCKER.md`, `kubernetes/README.md`,
  `CarRental.BookingService/asyncapi.yaml` (alle events), `CarRental.CarService/schema.graphql`, Swagger på hver service.

---

## 4. Status pr. krav

| Krav | Status | Hvor |
|---|---|---|
| 5 microservices | ✅ | User, Car, Booking, Payment, Notification |
| Asynkron messaging | ✅ | RabbitMQ: `booking.confirmed`, `booking.cancelled`, `payment.succeeded/failed/refunded` (se asyncapi.yaml) |
| REST + GraphQL, frontend bruger begge | ✅ | REST `/api/v1/...`; GraphQL i CarService (`cars`, `carsPage`, `carById`, `recommendCars`); Web: biler via GraphQL, booking/betaling via REST |
| JWT + Google OIDC | ✅ | UserService udsteder JWT; Google-login i Web → `POST /api/v1/auth/google` |
| AI | ✅ | CarService `recommendCars`: forfiltrering, Ollama rangerer, svar valideres mod kandidat-id'er, fallback ved fejl/timeout |
| DB pr. service + migrationer | ✅ | EF Core migrations i alle 4 DB-services |
| CQRS | ✅ | CarService (`cars` → `car_listings` read model via projector), BookingService (commands/queries adskilt) |
| Tombstone / snapshot | ✅ | Car: `IsDeleted`/`DeletedAt` + query filter. Booking: snapshot af bilens data på bookingen |
| Idempotens | ✅ | Payment og booking med `Idempotency-Key` (unik index, 422 ved genbrug med anden body) |
| Commutative handlers | ✅ | PaymentService `cancelled_bookings`-tabel (annullering før/efter betaling giver samme slutresultat) |
| Saga | ✅ | Booking → Payment → confirmed; annullering → `booking.cancelled` → refund → `payment.refunded` |
| Serverless | ✅ | NotificationService som KEDA ScaledJob |
| Autoscaling | ✅ | KEDA ScaledObjects (CPU + RabbitMQ-kølængde) |
| Monitoring | ✅ | Prometheus + Grafana dashboard (`monitoring/carrental-dashboard.yaml`) |
| Logging | ✅ (PR #22) | Loki + Alloy, JSON-logs, log-paneler og søgning i dashboardet |
| API-versionering | ✅ | `/api/v1/...` på alle REST-API'er (gamle ruter deprecated) |
| Paginering | ✅ | `carsPage` (GraphQL), `?page=&pageSize=` (REST), bookinghistorik |
| Test | ✅ | ~275 tests: unit, integration (Testcontainers), systemtest (docker compose), sikkerhed (401/403) |
| Statisk analyse | ✅ | CodeQL i CI |
| Dokumentation | ✅ | READMEs, Swagger, GraphQL-skema, AsyncAPI |
| **Arkitekturdiagram over hele systemet** | ❌ | Kun `docs/dev-environment.mmd`. Skal laves til rapport 2.1, 3.1 og 3.2 |
| **Caching (rapport 2.4.6)** | ⚠️ | Kun IMemoryCache i login-throttle. Enten tilføj caching (fx output cache på bilsøgning) eller beskriv det konceptuelt |
| **Rapporten** | ❌ | Ikke skrevet |

---

## 5. Det mangler (prioriteret)

1. **Merge PR #22** (Loki-logging) når CI er grøn. CI fejlede 10.12 kl. 16.51 pga. en GitHub-nedetid
   ("No server is currently available") i `docker/metadata-action` – ikke en kodefejl. Kør "Re-run failed jobs".
2. **Notification-køen oprettes ikke automatisk.** Køen `notification-service.booking-confirmed` oprettes af engangs-jobbet
   `kubernetes/notification-service/queue-setup-job.yaml`. Mister RabbitMQ sine data (fx ved Docker-genstart), finder KEDA
   ikke køen og starter ingen jobs → ingen mails. Løsning: lad en service der altid kører (fx BookingService ved opstart)
   eller en initContainer deklarere køen, eller kør setup-jobbet ved hver deploy.
   Hurtig fix: `kubectl delete job notification-queue-setup; kubectl apply -f kubernetes/notification-service/queue-setup-job.yaml`.
3. **CodeQL**: ~54 åbne advarsler. Ret 5–6 "Dereferenced variable may be null" i `CarRental.CarService/ReadModel/CarQueryService.cs`
   og `CarRental.Web/Pages/Cars/Index.cshtml.cs`. Resten er "Useless upcast" i autogenererede migrations og "Missing Dispose" i tests
   – kan ekskluderes i CodeQL-konfigurationen eller forklares i rapporten.
4. **Google-login på port 30020**: Abdis OAuth-klient har kun redirect-URI'erne for 6020 og 5020.
   Abdi skal tilføje `http://localhost:30020/signin-google`. Indtil da: `kubectl port-forward svc/web 6020:8080`.
5. **Arkitekturdiagram** over hele systemet (services, gateway, databaser, RabbitMQ, Ollama, monitoring).
6. **Rapporten** – Alis afsnit: **2.2 PaymentService** og **kapitel 3** (miljøer, Kubernetes, CI/CD, monitoring/logging,
   autoscaling, cloud-plan). Spørg brugeren om sprog (dansk/engelsk), før der skrives.
7. Valgfrit: admin kan kun oprette medarbejdere (`POST /api/v1/users/employees`), ikke andre admins.

---

## 6. Drift og faldgruber

- **Efter `git pull`**: `docker compose build` og `kubectl rollout restart deployment` – Kubernetes bruger de lokalt byggede images
  (`ghcr.io/saad1750/carrentalsystem/<service>:latest`, `imagePullPolicy: IfNotPresent`).
- **Kør kommandoer fra projektmappen** (`C:\Users\ali05\RiderProjects\CarRentalSystem111`), ellers findes `monitoring/...` ikke.
- **Docker Desktop skal køre** – fejlen "127.0.0.1:6443 … nægtede" betyder at Kubernetes er stoppet.
- **"relation already exists" / CrashLoop** efter migrationsændringer: gammel database. Nulstil den pågældende DB.
- **Hemmeligheder**: `.env` (git-ignoreret) til Docker Compose; Kubernetes-secret `google-oauth` til Google-login.
  Opret den fra `.env`:
  ```powershell
  kubectl delete secret google-oauth
  $envVars = (Get-Content .env | Where-Object { $_ -match '^GOOGLE_' }) -join "`n" | ConvertFrom-StringData
  kubectl create secret generic google-oauth --from-literal=GOOGLE_CLIENT_ID="$($envVars.GOOGLE_CLIENT_ID)" --from-literal=GOOGLE_CLIENT_SECRET="$($envVars.GOOGLE_CLIENT_SECRET)"
  kubectl rollout restart deployment/web deployment/user-service
  ```
  Skriv aldrig nøgler i `.env.example`, rapporten eller committede filer.
- **Grafana**: bruger `admin`, adgangskode:
  `kubectl get secret monitoring-grafana -n monitoring -o jsonpath="{.data.admin-password}" | ForEach-Object { [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($_)) }`.
  Dashboard: *Car Rental System – overblik*. Søg fx `booking 12` i "Søg i logs" for at se sagaen på tværs af services.
- **Rider viser røde streger** i nye `.cshtml`-filer ("Cannot resolve symbol Model/ViewData"): Riders cache, ikke kodefejl.
  File → Invalidate Caches.
- **Git**: arbejd på feature-branches og lav Pull Requests, så CI kører før main. Brugeren pusher selv.

---

## 7. Til eksamen (gode demo-punkter)

1. Book → betal → annullér på frontenden, og vis sagaen i Grafana-loggen (booking-, payment- og notification-service).
2. Idempotens: samme `Idempotency-Key` to gange giver samme betaling (Swagger på PaymentService).
3. GraphQL i Banana Cake Pop (`/graphql/`) og AI-anbefaling (vis fallback ved `kubectl scale deployment/ollama --replicas=0`).
4. Autoscaling: Grafana-panelet "Antal pods pr. service" og `kubectl get hpa`.
5. CI på GitHub: test, CodeQL, systemtest.

Vær klar til at forklare **hvorfor** hvert pattern er valgt, og hvad der sker ved fejl (RabbitMQ nede, Ollama langsom, dobbeltklik).
