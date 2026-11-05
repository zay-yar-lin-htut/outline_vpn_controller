# Central VPN Controller

Phase 4 foundation for a .NET 8 modular monolith that stores and manages registered Outline VPN server metadata. The Outline Management API client remains out of scope.

## Requirements

- .NET 8 SDK
- Docker Engine with Docker Compose
- MySQL is only required locally when running the API outside Docker

## Run locally

1. Set `ConnectionStrings__DefaultConnection` to a MySQL connection string in your shell or development configuration.
2. Run `dotnet run --project src/Api/CentralVpnController.Api.csproj`.
3. Open `http://localhost:5000/health` (or the URL printed by ASP.NET Core).

## Run with Docker Compose

Copy `.env.example` to `.env`, replace the database password and `SECRET_ENCRYPTION_KEY` placeholder, then run:

```bash
docker compose up --build
```

The API is available at `http://localhost:8080/health`; MySQL is available on the configured host port. If host port 3306 is occupied, set `MYSQL_PORT` to another local port; the internal API connection remains `mysql:3306`.

## Build and test

```bash
dotnet build CentralVpnController.slnx
dotnet test CentralVpnController.slnx
```

The API endpoints are `GET /health` and `GET /health/database`. The database endpoint performs a real EF Core connectivity check and returns HTTP 200 when MySQL is reachable.

## EF Core migrations

Database schema changes are managed with EF Core migrations. Phase 2 created the foundation tables and Phase 4 adds the normalized unique Outline server URL.

Create a migration:

```bash
dotnet ef migrations add <MigrationName> \
  --project src/Infrastructure/CentralVpnController.Infrastructure.csproj \
  --startup-project src/Api/CentralVpnController.Api.csproj \
  --output-dir Persistence/Migrations
```

Apply migrations to the configured MySQL database:

```bash
dotnet ef database update \
  --project src/Infrastructure/CentralVpnController.Infrastructure.csproj \
  --startup-project src/Api/CentralVpnController.Api.csproj
```

Check migration status:

```bash
dotnet ef migrations list \
  --project src/Infrastructure/CentralVpnController.Infrastructure.csproj \
  --startup-project src/Api/CentralVpnController.Api.csproj
```

For Docker Compose, start the stack first, then run the migration command with `ConnectionStrings__DefaultConnection` pointing to the published MySQL host port. The application does not call `EnsureCreated`; schema creation is controlled by migrations.

## Outline server metadata APIs

All Outline server endpoints require the Phase 3 `X-API-Key` Management API Key. Registration stores the Outline Management API credential encrypted with AES-256-GCM using `Security:SecretEncryptionKey` / `SECRET_ENCRYPTION_KEY`; the credential is never returned.

```text
POST /api/outline-servers
GET /api/outline-servers
GET /api/outline-servers/{id}
PUT /api/outline-servers/{id}/credential
POST /api/outline-servers/{id}/deactivate
POST /api/outline-servers/{id}/activate
```

Registration requires an absolute HTTPS `serverUrl`. These endpoints store metadata only and do not contact an Outline server. The Outline Management API integration is planned for a later phase.
