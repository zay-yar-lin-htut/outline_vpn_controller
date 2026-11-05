# Outline servers

All endpoints require `X-API-Key`. Registration URLs must be absolute HTTPS URLs. Management credentials are stored encrypted and never returned. `certificateSha256` is an optional SHA-256 certificate fingerprint used by the existing exact certificate pin feature.

## Register — `POST /api/outline-servers`
Body: `{"name":"Singapore","serverUrl":"https://host:port/management-path","managementApiKey":"<secret>","certificateSha256":null}`. Name required (≤200); credential required.
Success `201`: `{id,name,serverUrl,isActive,createdAt,updatedAt}`.
Errors: `400`, `401`, `409` (URL already registered).

## List — `GET /api/outline-servers`; detail — `GET /api/outline-servers/{id}`
Success `200`: list or single server using the response shape above. Detail errors: `401`, `404`.

## Activate/deactivate — `POST /api/outline-servers/{id}/activate` and `/deactivate`
No body. Success `200`: server response. Errors: `401`, `404`.

## Update credential — `PUT /api/outline-servers/{id}/credential`
Body: `{"managementApiKey":"<new-secret>","certificateSha256":"<optional 64 hex chars>"}`. Omit/null fingerprint to retain the current pin. Success `200`: server response. Errors: `400`, `401`, `404`.

## Outline information — `GET /api/outline-servers/{id}/info`
Success `200`: `{name,serverId,metricsEnabled,createdTimestampMs,version,portForNewAccessKeys,hostnameForAccessKeys,accessKeyDataLimit:{bytes}|null}`.
Errors: `401`, `404`, `409` inactive, `502` credential/Outline response, `503` network failure.
