# API keys

All routes require `X-API-Key`.

## Create — `POST /api/api-keys`
Body: `{"name":"Operations console"}`. `name` required, at most 100 characters.

Success `201`: `{"id":"guid","name":"Operations console","apiKey":"<shown-once>","warning":"Store this API key securely. It will not be shown again."}`.

Errors: `400`, `401`. The raw key is returned once and cannot be retrieved later.

## List — `GET /api/api-keys`
Success `200`: array of `{id,name,isActive,lastUsedAt,createdAt,updatedAt}`; `lastUsedAt` may be null.

## Revoke — `DELETE /api/api-keys/{id}`
Path `id`: API key GUID. Success `204`; errors `401`, `404`. Revocation deactivates the key.
