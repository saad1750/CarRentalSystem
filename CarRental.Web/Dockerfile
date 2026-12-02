# syntax=docker/dockerfile:1
# Multi-stage build for CarRental.Web.
# Build context = repo-roden (docker build -f CarRental.Web/Dockerfile .),
# så nuget.config fra roden bruges som i de andre services.
# Projektet bruger ikke CarRental.Shared, men nuget.config peger på
# ./local-nuget-feed, så mappen skal findes for at restore ikke fejler.

# ---------- Stage 1: build ----------
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY nuget.config ./
RUN mkdir -p local-nuget-feed

COPY CarRental.Web/CarRental.Web.csproj CarRental.Web/
RUN dotnet restore CarRental.Web/CarRental.Web.csproj

COPY CarRental.Web/ CarRental.Web/
RUN dotnet publish CarRental.Web/CarRental.Web.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false

# ---------- Stage 2: runtime ----------
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

USER $APP_UID

ENTRYPOINT ["dotnet", "CarRental.Web.dll"]
