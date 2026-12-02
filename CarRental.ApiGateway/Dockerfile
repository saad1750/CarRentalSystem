# syntax=docker/dockerfile:1
# Multi-stage build for CarRental.ApiGateway.
# Build context = repo-roden (docker build -f CarRental.ApiGateway/Dockerfile .),
# så nuget.config fra roden bruges som i de andre services.
# Projektet bruger ikke CarRental.Shared, men nuget.config peger på
# ./local-nuget-feed, så mappen skal findes for at restore ikke fejler.

# ---------- Stage 1: build ----------
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY nuget.config ./
RUN mkdir -p local-nuget-feed

COPY CarRental.ApiGateway/CarRental.ApiGateway.csproj CarRental.ApiGateway/
RUN dotnet restore CarRental.ApiGateway/CarRental.ApiGateway.csproj

COPY CarRental.ApiGateway/ CarRental.ApiGateway/
RUN dotnet publish CarRental.ApiGateway/CarRental.ApiGateway.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false

# ---------- Stage 2: runtime ----------
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

USER $APP_UID

ENTRYPOINT ["dotnet", "CarRental.ApiGateway.dll"]
