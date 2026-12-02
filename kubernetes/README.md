# Kubernetes – lokalt produktionslignende miljø

Manifests for hele Car Rental System. Én undermappe pr. komponent:

| Mappe | Indhold |
|---|---|
| `config/` | ConfigMap (fælles indstillinger) og Secret (passwords) |
| `user-db/`, `car-db/`, `booking-db/`, `payment-db/` | PostgreSQL pr. service: `deployment.yaml`, `service.yaml`, `persistentvolume.yaml` |
| `rabbitmq/` | Message broker: `deployment.yaml`, `service.yaml`, `persistentvolume.yaml` |
| `api-gateway/`, `web/` | API Gateway (YARP, JWT-tjek) og Razor Pages-frontend |
| `*-service/` | Microservices: `deployment.yaml`, `service.yaml` (NodePort) og evt. `scaledobject.yaml` (KEDA) |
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
| NotificationService | http://localhost:30004 |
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

## Monitorering (Prometheus + Grafana)

Installeres med Helm (kube-prometheus-stack). Ingen kodeændringer nødvendige:
Prometheus samler CPU, hukommelse, genstarter og antal pods for alle pods i clusteret,
og Grafana viser det som dashboards.

```powershell
winget install Helm.Helm        # én gang pr. computer (genstart PowerShell bagefter)
helm repo add prometheus-community https://prometheus-community.github.io/helm-charts
helm repo update
helm install monitoring prometheus-community/kube-prometheus-stack -n monitoring --create-namespace --set prometheus-node-exporter.hostRootFsMount.enabled=false
kubectl get pods -n monitoring  # vent til alle er Running
kubectl port-forward -n monitoring svc/monitoring-grafana 3000:80
```

`hostRootFsMount.enabled=false`: ellers crasher node-exporter på Docker Desktop.

Hent Grafana-passwordet (PowerShell) og åbn http://localhost:3000 med bruger `admin`:

```powershell
$pw = kubectl get secret -n monitoring monitoring-grafana -o jsonpath="{.data.admin-password}"
[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($pw))
```
Gode dashboards: *Kubernetes / Compute Resources / Namespace (Pods)* med namespace `default`.

Logs fra en enkelt service: `kubectl logs deployment/payment-service -f`

## Google-login (valgfrit)

user-service og web læser Googles OAuth-klient fra secret'en `google-oauth`. Den er valgfri og ligger aldrig i git.
Uden den virker almindeligt login, og Google-knappen vises bare ikke.

```powershell
kubectl create secret generic google-oauth --from-literal=GOOGLE_CLIENT_ID=<client id> --from-literal=GOOGLE_CLIENT_SECRET=<client secret>
kubectl rollout restart deployment/web deployment/user-service
```

Redirect URI i Google Cloud Console: `http://localhost:30020/signin-google`.

## Opdatér efter kodeændringer

```powershell
docker compose build                 # eller lad CI pushe nyt image
kubectl rollout restart deployment/payment-service
```

## Slet alt

```powershell
kubectl delete -R -f kubernetes
```
