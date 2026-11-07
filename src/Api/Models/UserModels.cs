namespace CentralVpnController.Api.Models;

public sealed record CreateUserRequest(string? ExternalId, string? DisplayName);

public sealed record UserResponse(
    Guid Id,
    string ExternalId,
    string? DisplayName,
    bool IsActive,
    DateTime CreatedAt,
    DateTime UpdatedAt);
