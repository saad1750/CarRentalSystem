# Installation guide – Car Rental System

A short guide for a new group member: how the code is organised, and how to start the system with
its databases in the development environment (Docker Compose) and in the local Kubernetes cluster.

**Repository:** https://github.com/saad1750/CarRentalSystem

## 1. How the codebase is organised

| Folder | Content |
|---|---|
| `CarRental.UserService`, `CarService`, `BookingService`, `PaymentService`, `NotificationService` | The five microservices, each with its own solution, Dockerfile, README and migrations |
| `CarRental.<Service>.Tests` | Unit and integration tests for each service |
| `CarRental.System.Tests` | System test against the running system |
| `CarRental.ApiGateway`, `CarRental.Web` | YARP gateway and Razor Pages frontend |
| `CarRental.Shared` | Shared events, DTOs and enums (NuGet package) |
| `docker-compose.yml`, `.env.example` | Development environment |
| `kubernetes/`, `monitoring/` | Kubernetes manifests, KEDA, Prometheus/Loki/Grafana |

## 2. Install once per computer

- Docker Desktop
- .NET 8 SDK
- Git
- Optional: Rider or Visual Studio

## 3. Development environment (Docker Compose)

```powershell
git clone https://github.com/saad1750/CarRentalSystem.git
cd CarRentalSystem
copy .env.example .env          # macOS/Linux: cp .env.example .env
docker compose up -d --build
docker compose ps               # all containers Up / healthy
```

`.env` holds passwords, ports and keys and must never be committed. The default values work.
Google login is optional: ask the group for `GOOGLE_CLIENT_ID` and `GOOGLE_CLIENT_SECRET`.

**Databases.** Nothing is created by hand. When a service starts, it waits for its own PostgreSQL
container, runs its EF Core migrations and inserts test data if the database is empty
(`SEED_TEST_DATA=true`). The data is kept in Docker volumes. To start over with fresh test data:

```powershell
docker compose down -v
docker compose up -d --build
```

**Open:** website http://localhost:6020 · gateway http://localhost:6010 · Swagger on ports 6001, 6002, 6003
and 6005 · RabbitMQ http://localhost:15672 · Mailpit http://localhost:8025 · Grafana http://localhost:6030

**Test users** (password `Test123!`): `lars@test.dk` (customer), `employee@carrental.dk`, `admin@carrental.dk`.

**Working on one service in Rider:** `docker compose stop car-service`, then run it from Rider.
After a fresh clone, build the shared package first:

```powershell
dotnet build CarRental.Shared
dotnet build CarRentalSystem.sln
dotnet test CarRentalSystem.sln
```

## 4. Kubernetes (local production-like environment)

1. Docker Desktop → Settings → Kubernetes → *Enable Kubernetes* (kubeadm). Check: `kubectl get nodes`.
2. Install metrics-server and KEDA once per cluster:

   ```powershell
   kubectl apply -f https://github.com/kubernetes-sigs/metrics-server/releases/latest/download/components.yaml
   kubectl patch deployment metrics-server -n kube-system --type=json --patch-file scripts/metrics-server-patch.json
   kubectl apply --server-side -f https://github.com/kedacore/keda/releases/download/v2.16.1/keda-2.16.1.yaml
   ```

3. Build the images locally (the manifests use them with `imagePullPolicy: IfNotPresent`):

   ```powershell
   docker compose build
   ```

4. Optional – Google login: create the secret from `.env`:

   ```powershell
   $g = (Get-Content .env | Where-Object { $_ -match '^GOOGLE_' }) -join "`n" | ConvertFrom-StringData
   kubectl create secret generic google-oauth --from-literal=GOOGLE_CLIENT_ID=$($g.GOOGLE_CLIENT_ID) --from-literal=GOOGLE_CLIENT_SECRET=$($g.GOOGLE_CLIENT_SECRET)
   ```

   Google only accepts the redirect URI `http://localhost:30020/signin-google` if it is added to the OAuth client.

5. Deploy everything and wait until all pods are `Running`:

   ```powershell
   kubectl apply -R -f kubernetes
   kubectl get pods -w
   ```

**Databases.** Each database runs as its own pod with a PersistentVolume. The services run the same
migrations and test data on startup as in Docker Compose, so no manual step is needed. The job
`notification-queue-setup` creates the RabbitMQ queue for the Notification Service.

**Open:** website http://localhost:30020 · gateway http://localhost:30010 · Swagger on ports 30001,
30002, 30003 and 30005 · RabbitMQ http://localhost:31672

**Monitoring (optional):** Prometheus, Loki, Alloy and Grafana are installed with Helm.
See `kubernetes/README.md` → "Monitorering og logging".

More detail: `README.md`, `DOCKER.md`, `kubernetes/README.md` and the README in each service.
