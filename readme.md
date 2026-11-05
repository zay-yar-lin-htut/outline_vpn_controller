# Central VPN Controller

Phase 2 database foundation for a .NET 8 modular monolith that will manage multiple Outline VPN servers in later phases.

## Requirements

- .NET 8 SDK
- Docker Engine with Docker Compose
- MySQL is only required locally when running the API outside Docker

## Run locally

1. Set `ConnectionStrings__DefaultConnection` to a MySQL connection string in your shell or development configuration.
2. Run `dotnet run --project src/Api/CentralVpnController.Api.csproj`.
3. Open `http://localhost:5000/health` (or the URL printed by ASP.NET Core).

## Run with Docker Compose

Copy `.env.example` to `.env`, replace the placeholder password, then run:

```bash
docker compose up --build
```

The API is available at `http://localhost:8080/health`; MySQL is available on the configured host port.

## Build and test

```bash
dotnet build CentralVpnController.slnx
dotnet test CentralVpnController.slnx
```

The API endpoints are `GET /health` and `GET /health/database`. The database endpoint performs a real EF Core connectivity check and returns HTTP 200 when MySQL is reachable.

## EF Core migrations

Database schema changes are managed with EF Core migrations. The initial Phase 2 migration creates the foundation tables for users, management API keys, Outline servers, and user/API-key relationships.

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
