namespace CentralVpnController.Api.Models;

public sealed record EventLogResponse(
    Guid Id,
    string Level,
    string EventType,
    string Message,
    Guid? OutlineServerId,
    Guid? OutlineAccessKeyId,
    DateTime CreatedAt);

public sealed record ArchiveResponse(
    Guid Id,
    Guid OutlineServerId,
    string OutlineAccessKeyId,
    string KeyName,
    string Reason,
    DateTime CreatedAt);
