# Users

All endpoints require `X-API-Key`.

## Create — `POST /api/users`
Body `{"externalId":"customer-123","displayName":"Example"}`. External ID required (≤200); display name optional (≤200).
Success `201`: `{id,externalId,displayName,isActive,createdAt,updatedAt}`. Errors `400`, `401`, `409` duplicate external ID.

## List — `GET /api/users`; detail — `GET /api/users/{id}`
Success `200`: array or single user response. Detail errors `401`, `404`.

## List user's keys — `GET /api/users/{userId}/access-keys`
Success `200`: array of access-key responses (shape in [Access keys](access-keys.md)); errors `401`, `404`, `502`.

## Assign — `POST /api/users/{userId}/access-keys/{accessKeyId}`
No body. Success `200`: access-key response. Errors `401`, `404`, `409` (inactive user/key or key already assigned), `502`.

## Unassign — `DELETE /api/users/{userId}/access-keys/{accessKeyId}`
Success `204`; errors `401`, `404`. Clears ownership but does not revoke the key.
