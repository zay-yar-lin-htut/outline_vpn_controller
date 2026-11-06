using CentralVpnController.Application.Outline.Models;

namespace CentralVpnController.Application.Outline;

public interface IOutlineManagementClient
{
    Task<OutlineServerInfoDto> GetServerInfoAsync(Guid serverId, CancellationToken cancellationToken = default);

    Task<OutlineAccessKeyDto> CreateAccessKeyAsync(
        Guid serverId,
        OutlineAccessKeyCreateRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OutlineAccessKeyDto>> GetAccessKeysAsync(
        Guid serverId,
        CancellationToken cancellationToken = default);

    Task<OutlineAccessKeyDto> GetAccessKeyAsync(
        Guid serverId,
        string outlineAccessKeyId,
        CancellationToken cancellationToken = default);

    Task DeleteAccessKeyAsync(
        Guid serverId,
        string outlineAccessKeyId,
        CancellationToken cancellationToken = default);

    Task SetAccessKeyDataLimitAsync(
        Guid serverId,
        string outlineAccessKeyId,
        long limitBytes,
        CancellationToken cancellationToken = default);

    Task RemoveAccessKeyDataLimitAsync(
        Guid serverId,
        string outlineAccessKeyId,
        CancellationToken cancellationToken = default);

    Task<long> GetAccessKeyUsageAsync(
        Guid serverId,
        string outlineAccessKeyId,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Usage metrics are not supported by this client.");

    Task<IReadOnlyDictionary<string, long>> GetAccessKeyUsagesAsync(
        Guid serverId,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Usage metrics are not supported by this client.");
}
