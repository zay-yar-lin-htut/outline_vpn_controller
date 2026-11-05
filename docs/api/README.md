# Central API

Base URL is the ASP.NET Core origin (for example `http://localhost:8080`); append the paths below. Health checks are anonymous; all `/api/*` endpoints require `X-API-Key: <Management API Key>`. The browser client calls Central API only.

## Navigation
- [Authentication](authentication.md)
- [API keys](api-keys.md)
- [Outline servers](outline-servers.md)
- [Access keys, expiration, data limits, and usage](access-keys.md)
- [Users and assignments](users.md)

## Common status codes
- `200 OK`: successful read or update
- `201 Created`: resource created; API-key creation returns the generated key once
- `204 No Content`: successful delete/unassign
- `400 Bad Request`: invalid request
- `401 Unauthorized`: absent or invalid management key
- `404 Not Found`: resource missing
- `409 Conflict`: duplicate or incompatible resource state
- `500 Internal Server Error`: internal operation failure
- `502 Bad Gateway` / `503 Service Unavailable`: registered Outline server request failure

## Health
- `GET /health` — anonymous `200 {"status":"ok"}`
- `GET /health/database` — anonymous `200 {"status":"ok"}` or `503`
