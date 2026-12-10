# Kubernetes – lokalt produktionslignende miljø

Manifests for hele Car Rental System. Én undermappe pr. komponent:

| Mappe | Indhold |
|---|---|
| `config/` | ConfigMap (fælles indstillinger) og Secret (passwords) |
| `user-db/`, `car-db/`, `booking-db/`, `payment-db/` | PostgreSQL pr. service: `deployment.yaml`, `service.yaml`, `persistentvolume.yaml` |
| `rabbitmq/` | Message broker: `deployment.yaml`, `service.yaml`, `persistentvolume.yaml` |
| `api-gateway/`, `web/` | API Gateway (YARP, JWT-tjek) og Razor Pages-frontend |
| `*-service/` | Microservices: `deployment.yaml`, `service.yaml` (NodePort) og evt. `scaledobject.yaml` (KEDA) |
| `ollama/` | Lokal sprogmodel (LLM) til Car Service' AI-anbefalinger. Henter modellen ved første start (~1,3 GB). |
| `keda/` | KEDA's adgang til RabbitMQ (bruges af autoscaling på kø-længde) |

## Forudsætninger (én gang pr. computer)

1. **Docker Desktop** → Settings → Kubernetes → *Enable Kubernetes* (provisioning: **kubeadm**) → Apply & restart.
   Hvis det ikke virker: `wsl -v` og `wsl --update`.
2. **kubectl** (følger med Docker Desktop). Tjek: `kubectl get nodes` → `docker-desktop Ready`.
3. **Lens** (gratis GUI): https://k8slens.dev/ – forbind til `docker-desktop`.
4. **Images**: CI/CD (GitHub Actions) bygger og pusher alle services til
   `ghcr.io/saad1750/carrentalsystem/<service>:latest`.
   Lokalt kan de også bygges med `docker compose build`.

## Installér metrics-server og KEDA (én gang pr. cluster)

```powershell
# metrics-server: måler CPU, bruges af KEDA's cpu-triggers
kubectl apply -f https://github.com/kubernetes-sigs/metrics-server/releases/latest/download/components.yaml
kubectl patch deployment metrics-server -n kube-system --type=json --patch-file scripts/metrics-server-patch.json

# KEDA: event-driven autoscaling (ScaledObject) og serverless jobs (ScaledJob)
kubectl apply --server-side -f https://github.com/kedacore/keda/releases/download/v2.16.1/keda-2.16.1.yaml
kubectl get pods -n keda   # vent til alle er Running
```

## Deploy

Fra roden af repoet:

```powershell
kubectl apply -R -f kubernetes
kubectl get pods -w
```

Efter 1–2 minutter er alle pods `Running 1/1`. Et par genstarter i starten er normalt (services venter på databaser og RabbitMQ).

## Adgang fra localhost (NodePort)

| Service | URL |
|---|---|
| **Hjemmeside (web)** | **http://localhost:30020** |
| API Gateway | http://localhost:30010/health |
| UserService | http://localhost:30001/swagger |
| CarService | http://localhost:30002/swagger |
| BookingService | http://localhost:30003/swagger |
| PaymentService | http://localhost:30005/swagger |
| RabbitMQ UI | http://localhost:31672 (carrental / skift-mig) |

Virker en NodePort ikke, kan man altid port-forwarde:
`kubectl port-forward svc/payment-service 7005:8080` → http://localhost:7005/swagger

## Autoscaling (KEDA)

```powershell
kubectl get scaledobjects
kubectl get hpa          # KEDA opretter HPA'er bag kulissen
kubectl top pods
```

| Service | Triggers | Min–max |
|---|---|---|
| car-service | CPU > 70 % | 1–5 |
| booking-service | CPU > 70 %, > 10 beskeder i `booking-service.payment-events` | 1–4 |
| payment-service | CPU > 70 %, > 10 beskeder i `payment-service.booking-events` | 1–4 |

**notification-service** kører som serverless **ScaledJob** (`notification-service/scaledjob.yaml`) og ikke som Deployment:
KEDA starter et Job, når der ligger beskeder i `notification-service.booking-confirmed` (ét job pr. 100 beskeder, max 5).
Jobbet tømmer køen og afslutter, så der kører 0 pods, når der ikke er noget at sende. Ingen NodePort, fordi jobbet ikke har HTTP-endpoints.
`notification-service/queue-setup-job.yaml` opretter køen ved deploy, så ingen `booking.confirmed`-events går tabt, før første job har kørt.

```powershell
kubectl get scaledjobs
kubectl get jobs -w      # nye jobs dukker op, når der laves bookinger
```

## Monitorering og logging (Prometheus, Loki og Grafana)

Ingen kodeændringer nødvendige – alt installeres med Helm i namespacet `monitoring`:

| Værktøj | Opgave |
|---|---|
| **Prometheus** | Metrics: CPU, hukommelse, genstarter og antal pods for alle pods |
| **Loki** | Logs: samler loggene fra alle services ét sted, så man kan søge på tværs |
| **Grafana Alloy** | Opsamler: læser loggene fra alle pods og sender dem til Loki |
| **Grafana** | Viser metrics og logs i ét dashboard |

### Installér (én gang pr. cluster)

```powershell
winget install Helm.Helm        # én gang pr. computer (genstart PowerShell bagefter)
helm repo add prometheus-community https://prometheus-community.github.io/helm-charts
helm repo add grafana https://grafana.github.io/helm-charts
helm repo update

# Metrics + Grafana
helm install monitoring prometheus-community/kube-prometheus-stack -n monitoring --create-namespace --set prometheus-node-exporter.hostRootFsMount.enabled=false

# Logs: Loki (lager) og Alloy (opsamler)
helm install loki grafana/loki -n monitoring -f monitoring/loki-values.yaml
helm install alloy grafana/alloy -n monitoring -f monitoring/alloy-values.yaml

# Loki som datakilde i Grafana + vores dashboard
kubectl apply -f monitoring/loki-datasource.yaml
kubectl apply -f monitoring/carrental-dashboard.yaml
kubectl rollout restart deployment monitoring-grafana -n monitoring

kubectl get pods -n monitoring   # vent til alt er Running
```

Services skriver logs som JSON (én linje pr. log), sat i `config/configmap.yaml`
(`Logging__Console__FormatterName=json`). Efter ændringen: `kubectl apply -R -f kubernetes`
og `kubectl rollout restart deployment`.

### Åbn Grafana

```powershell
kubectl port-forward svc/monitoring-grafana -n monitoring 3000:80
# Password til brugeren admin:
kubectl get secret monitoring-grafana -n monitoring -o jsonpath="{.data.admin-password}" | ForEach-Object { [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($_)) }
```

http://localhost:3000 → Dashboards → **Car Rental System – overblik**:

- Øverst: CPU, hukommelse, antal pods (autoscaling) og genstarter (Prometheus).
- Nederst: **advarsler og fejl pr. service** og **logs fra alle services** (Loki).
  Skriv fx et booking-id i søgefeltet øverst for at følge hele sagaen på tværs af
  Booking, Payment og Notification.

Fri søgning: **Explore** → datakilde **Loki**, fx

```logql
{namespace="default", app="payment-service"} | json | LogLevel="Error"
{namespace="default"} |= "booking 12"
```

### I produktion

Loki kører her som én pod med lokal disk og gemmer logs i 72 timer. I en rigtig cloud
ville Loki køre skaleret med objekt-storage (fx Azure Blob/S3), eller man ville bruge en
managed løsning (Grafana Cloud, Azure Monitor). Princippet er det samme: services skriver
til stdout, en opsamler sender loggene videre, og man søger ét sted.
