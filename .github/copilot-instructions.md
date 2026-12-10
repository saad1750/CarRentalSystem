# Instruktioner til GitHub Copilot

- Svar brugeren på **dansk**.
- Læs **`docs/HANDOVER.md`** først: opgavekrav, gruppefordeling, status pr. krav, hvad der mangler og kendte faldgruber.
- Projekt: CarRentalSystem, .NET 8 microservices (User, Car, Booking, Payment, Notification) + ApiGateway (YARP) + Web (Razor Pages).
  PostgreSQL pr. service (EF Core migrations), RabbitMQ, GraphQL (HotChocolate) i CarService, Ollama-AI, Kubernetes + KEDA, Prometheus/Grafana/Loki.
- REST-ruter er versionerede (`/api/v1/...`). Bevar de gamle ruter (deprecated) og eksisterende JSON-felter, så klienter ikke går i stykker.
- Hver service ejer sin egen database. Services må ikke læse hinandens databaser; brug RabbitMQ-events eller REST.
- Ændrer du en model med database: lav en EF Core migration (`dotnet ef migrations add <Navn> --project <Service>`).
- Tilføj eller ret tests sammen med koden. CI (`.github/workflows/docker-publish.yml`) kører unit-, integrations- og systemtests samt CodeQL.
- Commit aldrig hemmeligheder (`.env`, Google-nøgler, adgangskoder). `.env.example` skal kun have tomme/dev-værdier.
- Arbejd på feature-branches og lav Pull Requests mod `main`.
