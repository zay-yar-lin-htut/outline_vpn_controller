# Access keys, expiration, data limits, and usage

All paths require `X-API-Key`. Common access-key response: `{id,outlineServerId,outlineAccessKeyId,name,accessUrl,isActive,expiresAt,dataLimitBytes,bytesTransferred,remainingBytes,createdAt,updatedAt}`. `accessUrl` is returned by the Central API for active keys; treat it as a secret. Expired keys are effectively inactive and do not return the URL.

## Create — `POST /api/outline-servers/{serverId}/access-keys`
Body: `{"name":"Client","expiresAt":null,"dataLimitBytes":null}`. Limit must be positive or null; expiration must be future UTC or null.
Success `201`: access-key response. Errors `400`, `401`, `404`, `409`, `502`, `503`.

## List — `GET /api/outline-servers/{serverId}/access-keys`; detail — `GET /api/outline-servers/{serverId}/access-keys/{id}`
Success `200`: array or response. Errors `401`, `404`, `502`.

## Revoke — `DELETE /api/outline-servers/{serverId}/access-keys/{id}`
Success `204`; errors `401`, `404`, `409`, `502`, `503`. Marks the local key inactive and removes assignment.

## Expiration — `PUT /api/outline-servers/{serverId}/access-keys/{id}/expiration`
Body `{"expiresAt":"2027-01-01T00:00:00Z"}` or `{"expiresAt":null}` to remove expiration. Success `200` access-key response. Errors `400`, `401`, `404`, `409`.

## Data limit — `PUT /api/outline-servers/{serverId}/access-keys/{id}/data-limit`
Body `{"dataLimitBytes":1073741824}` or null to remove. Positive integer otherwise. Success `200` access-key response. Errors `400`, `401`, `404`, `409`, `502`, `503`.

## Usage — `GET /api/outline-servers/{serverId}/access-keys/{id}/usage`
Success `200`: `{accessKeyId,bytesTransferred,dataLimitBytes,remainingBytes,recordedAt}`; limit/remaining/recordedAt may be null. Errors `401`, `404`.
