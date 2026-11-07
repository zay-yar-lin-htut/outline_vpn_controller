namespace CentralVpnController.Api.Models;

public sealed record CreateApiKeyRequest(string Name);

public sealed record CreateApiKeyResponse(Guid Id, string Name, string ApiKey, string Warning);

public sealed record ApiKeyMetadataResponse(
    Guid Id,
    string Name,
    bool IsActive,
    DateTime? LastUsedAt,
    DateTime CreatedAt,
    DateTime UpdatedAt);
