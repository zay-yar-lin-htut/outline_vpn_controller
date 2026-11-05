# Central VPN Controller

Phase 7 foundation for a .NET 8 modular monolith that stores registered Outline VPN servers, centrally manages encrypted Outline Access Keys, and maps those keys to Central API Users.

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

Database schema changes are managed with EF Core migrations. Phase 2 created the foundation tables, Phase 4 added the normalized unique Outline server URL, Phase 6 added centrally managed Outline Access Keys, and Phase 7 adds nullable User ownership for existing-key compatibility.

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

Registration requires an absolute HTTPS `serverUrl`. Access Key endpoints use only the registered server ID and never accept arbitrary outbound URLs.

## Outline Management API connectivity

Phase 5 uses the official Outline Server Management OpenAPI contract from the Outline Server project. The implemented operation is:

```text
GET /server
```

The client sends the decrypted registered credential as:

```http
Authorization: Bearer <outline-management-credential>
```

The protected connectivity endpoint is:

```text
GET /api/outline-servers/{id}/info
```

The URL is always loaded from the registered server record; callers cannot provide an arbitrary outbound URL. The operation has a 15-second timeout, supports cancellation, does not retry, and returns typed server information. No real Outline server is configured by default, so automated verification uses a fake HTTP handler.

## Outline Access Key APIs

All Access Key endpoints require the Central Management API `X-API-Key`:

```text
POST /api/outline-servers/{serverId}/access-keys
GET /api/outline-servers/{serverId}/access-keys
GET /api/outline-servers/{serverId}/access-keys/{id}
DELETE /api/outline-servers/{serverId}/access-keys/{id}
```

Access URLs are encrypted at rest with the existing AES-256-GCM service. Revocation marks the local record inactive and does not return its access URL. User mapping, expiration, bandwidth limits, and usage tracking are not implemented.

## User APIs and Access Key mapping

All User and mapping endpoints require the Central Management API `X-API-Key`:

```text
POST /api/users
GET /api/users
GET /api/users/{id}
POST /api/users/{userId}/access-keys/{accessKeyId}
GET /api/users/{userId}/access-keys
DELETE /api/users/{userId}/access-keys/{accessKeyId}
```

Assignment changes only local ownership and never creates or moves an Outline Access Key. Unassignment clears `UserId` without revoking the remote key. The nullable ownership column preserves legacy Phase 6 keys as unassigned until explicitly mapped.

## Access Key expiration

Access Key creation accepts an optional future UTC `expiresAt`, and expiration can be changed or removed through:

```text
PUT /api/outline-servers/{serverId}/access-keys/{id}/expiration
```

The Central API reports expired keys as inactive until the hosted expiration worker revokes them from Outline. The worker polls active expired keys in bounded batches, treats remote `404` as already revoked, and retries other failures on a later cycle. Its interval is configured through `Expiration:PollingIntervalSeconds` or the environment variable `EXPIRATION__POLLINGINTERVALSECONDS`.

## Access Key bandwidth limits

Access Keys optionally support a positive byte limit through creation and:

```text
PUT /api/outline-servers/{serverId}/access-keys/{id}/data-limit
```

`dataLimitBytes: null` removes the limit. The Central API synchronizes the setting with Outline using its authenticated data-limit endpoints, updates local state only after remote success, and exposes the configured numeric byte value in safe Access Key responses. Usage tracking is not implemented.
