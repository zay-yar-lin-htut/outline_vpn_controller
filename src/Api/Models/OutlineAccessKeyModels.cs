namespace CentralVpnController.Api.Models;

public sealed record CreateAccessKeyRequest(
    string? Name,
    DateTimeOffset? ExpiresAt = null,
    long? DataLimitBytes = null);

public sealed record UpdateAccessKeyExpirationRequest(DateTimeOffset? ExpiresAt);

public sealed record UpdateAccessKeyDataLimitRequest(long? DataLimitBytes);

public sealed record OutlineAccessKeyResponse(
    Guid Id,
    Guid OutlineServerId,
    string OutlineAccessKeyId,
    string Name,
    string? AccessUrl,
    bool IsActive,
    DateTime? ExpiresAt,
    long? DataLimitBytes,
    long BytesTransferred,
    long? RemainingBytes,
    DateTime CreatedAt,
    DateTime UpdatedAt);

public sealed record OutlineAccessKeyUsageResponse(
    Guid AccessKeyId,
    long BytesTransferred,
    long? DataLimitBytes,
    long? RemainingBytes);
