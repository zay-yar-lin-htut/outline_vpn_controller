namespace CentralVpnController.Api.Models;

public sealed record RegisterOutlineServerRequest(
    string? Name,
    string? ServerUrl,
    string? ManagementApiKey,
    string? CertificateSha256 = null);

public sealed record UpdateOutlineCredentialRequest(
    string? ManagementApiKey,
    string? CertificateSha256 = null);

public sealed record OutlineServerResponse(
    Guid Id,
    string Name,
    string ServerUrl,
    bool IsActive,
    DateTime CreatedAt,
    DateTime UpdatedAt);

public sealed record SyncResponse(
    Guid ServerId,
    int Changed,
    DateTime SynchronizedAt);
