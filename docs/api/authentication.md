# Authentication

## Central Management API key
Every `/api/*` endpoint uses `X-API-Key`. The API key is not a bearer token and must not be put in a URL. Missing/invalid credentials return `401`.

```http
GET /api/outline-servers HTTP/1.1
Host: localhost:8080
X-API-Key: <management-api-key>
```

`GET /health` and `GET /health/database` are anonymous health endpoints. Create/list/revoke management keys using [API keys](api-keys.md). The generated value is returned only by create; store it securely.
