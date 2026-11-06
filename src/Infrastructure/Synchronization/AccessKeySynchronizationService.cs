using CentralVpnController.Application.Outline;
using CentralVpnController.Application.Security;
using CentralVpnController.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CentralVpnController.Infrastructure.Synchronization;

public sealed class AccessKeySynchronizationService(
    ApplicationDbContext db,
    IOutlineManagementClient outlineClient,
    ISecretEncryptionService encryption)
{
    public async Task<int> SynchronizeServerAsync(
        Guid serverId,
        bool includeUsage,
        CancellationToken cancellationToken = default)
    {
        var serverExists = await db.OutlineServers.AsNoTracking()
            .AnyAsync(x => x.Id == serverId, cancellationToken);
        if (!serverExists) throw new OutlineServerNotFoundException(serverId);

        // Outline's server-info metricsEnabled flag is not reliable for all
        // deployments. The supported transfer endpoint is the source of truth,
        // matching outline-api-demo.ps1.
        await outlineClient.GetServerInfoAsync(serverId, cancellationToken);
        var collectUsage = includeUsage;
        var remoteKeys = await outlineClient.GetAccessKeysAsync(serverId, cancellationToken);
        var remoteById = remoteKeys.ToDictionary(x => x.Id, StringComparer.Ordinal);
        var localKeys = await db.OutlineAccessKeys
            .Where(x => x.OutlineServerId == serverId)
            .ToListAsync(cancellationToken);
        var localByRemoteId = localKeys.ToDictionary(x => x.OutlineAccessKeyId, StringComparer.Ordinal);
        var changed = 0;

        foreach (var local in localKeys)
        {
            if (!remoteById.TryGetValue(local.OutlineAccessKeyId, out var remote))
            {
                try
                {
                    remote = await outlineClient.GetAccessKeyAsync(
                        serverId, local.OutlineAccessKeyId, cancellationToken);
                }
                catch (OutlineApiException exception) when (exception.StatusCode == 404)
                {
                    if (local.IsActive)
                    {
                        local.IsActive = false;
                        local.UserId = null;
                        changed++;
                    }
                    continue;
                }
            }

            if (!string.IsNullOrWhiteSpace(remote.Name) && local.Name != remote.Name)
            {
                local.Name = remote.Name;
                changed++;
            }

            var remoteLimit = remote.DataLimit?.Bytes;
            if (local.DataLimitBytes != remoteLimit)
            {
                local.DataLimitBytes = remoteLimit;
                changed++;
            }

            if (collectUsage)
            {
                var usage = await outlineClient.GetAccessKeyUsageAsync(
                    serverId, local.OutlineAccessKeyId, cancellationToken);
                if (usage < 0) throw new InvalidOperationException("Outline returned negative usage.");

                var latest = await db.OutlineAccessKeyUsages.AsNoTracking()
                    .Where(x => x.OutlineAccessKeyId == local.Id)
                    .OrderByDescending(x => x.RecordedAt)
                    .ThenByDescending(x => x.Id)
                    .FirstOrDefaultAsync(cancellationToken);
                if (latest?.BytesTransferred != usage)
                {
                    db.OutlineAccessKeyUsages.Add(new Domain.OutlineAccessKeyUsage
                    {
                        OutlineAccessKeyId = local.Id,
                        BytesTransferred = usage,
                        RecordedAt = DateTime.UtcNow
                    });
                    changed++;
                }
            }
        }

        foreach (var remote in remoteKeys)
        {
            if (localByRemoteId.ContainsKey(remote.Id)) continue;
            if (string.IsNullOrWhiteSpace(remote.AccessUrl)) continue;

            var imported = new Domain.OutlineAccessKey
            {
                OutlineServerId = serverId,
                OutlineAccessKeyId = remote.Id,
                Name = string.IsNullOrWhiteSpace(remote.Name) ? remote.Id : remote.Name,
                AccessUrlEncrypted = encryption.Encrypt(remote.AccessUrl),
                IsActive = true,
                DataLimitBytes = remote.DataLimit?.Bytes
            };
            db.OutlineAccessKeys.Add(imported);
            localByRemoteId.Add(remote.Id, imported);
            changed++;

            if (collectUsage)
            {
                var usage = await outlineClient.GetAccessKeyUsageAsync(
                    serverId, remote.Id, cancellationToken);
                if (usage < 0) throw new InvalidOperationException("Outline returned negative usage.");
                db.OutlineAccessKeyUsages.Add(new Domain.OutlineAccessKeyUsage
                {
                    OutlineAccessKeyId = imported.Id,
                    BytesTransferred = usage,
                    RecordedAt = DateTime.UtcNow
                });
            }
        }

        if (changed > 0) await db.SaveChangesAsync(cancellationToken);
        return changed;
    }
}
