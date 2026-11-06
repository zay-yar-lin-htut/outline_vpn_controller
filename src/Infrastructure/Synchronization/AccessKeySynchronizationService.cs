using CentralVpnController.Application.Outline;
using CentralVpnController.Application.Security;
using CentralVpnController.Infrastructure.Persistence;
using System.Text.Json;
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
        var usages = includeUsage
            ? await outlineClient.GetAccessKeyUsagesAsync(serverId, cancellationToken)
            : null;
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
                if (!usages!.TryGetValue(local.OutlineAccessKeyId, out var usage))
                    continue;
                if (usage < 0) throw new InvalidOperationException("Outline returned negative usage.");

                var latest = await db.OutlineAccessKeyUsages
                    .FirstOrDefaultAsync(x => x.OutlineAccessKeyId == local.Id, cancellationToken);
                var todayUsage = Math.Max(usage - (latest?.TodayBytesTransferred ?? 0), 0);
                if (latest is null)
                {
                    db.OutlineAccessKeyUsages.Add(new Domain.OutlineAccessKeyUsage
                    {
                        OutlineAccessKeyId = local.Id,
                        TotalBytesTransferred = usage,
                        TodayBytesTransferred = usage,
                        TodayUsage = usage
                    });
                    changed++;
                }
                else if (latest.TodayBytesTransferred != usage)
                {
                    latest.TotalBytesTransferred += todayUsage;
                    latest.TodayBytesTransferred = usage;
                    latest.TodayUsage = todayUsage;
                    changed++;
                }

                var total = latest?.TotalBytesTransferred ?? usage;
                if (local.DataLimitBytes is long limit && total >= limit)
                {
                    await ArchiveAndRevokeAsync(local, total, limit, cancellationToken);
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
                if (usages!.TryGetValue(remote.Id, out var usage) && usage >= 0)
                    db.OutlineAccessKeyUsages.Add(new Domain.OutlineAccessKeyUsage
                    {
                        OutlineAccessKeyId = imported.Id,
                        TotalBytesTransferred = usage,
                        TodayBytesTransferred = usage,
                        TodayUsage = usage
                    });
            }
        }

        if (changed > 0) await db.SaveChangesAsync(cancellationToken);
        return changed;
    }

    private async Task ArchiveAndRevokeAsync(
        Domain.OutlineAccessKey key,
        long totalBytes,
        long limitBytes,
        CancellationToken cancellationToken)
    {
        await outlineClient.DeleteAccessKeyAsync(
            key.OutlineServerId, key.OutlineAccessKeyId, cancellationToken);

        var payload = new
        {
            key.Id,
            key.OutlineServerId,
            key.OutlineAccessKeyId,
            key.Name,
            key.UserId,
            key.ExpiresAt,
            key.DataLimitBytes,
            TotalBytesTransferred = totalBytes,
            LimitReached = limitBytes,
            ArchivedAt = DateTime.UtcNow
        };
        db.AccessKeyArchives.Add(new Domain.AccessKeyArchive
        {
            OutlineServerId = key.OutlineServerId,
            OutlineAccessKeyId = key.OutlineAccessKeyId,
            KeyName = key.Name,
            Reason = "DataLimitReached",
            JsonPayload = JsonSerializer.Serialize(payload)
        });
        db.CentralEventLogs.Add(new Domain.CentralEventLog
        {
            Level = "Information",
            EventType = "AccessKeyRevoked",
            Message = $"Access key '{key.Name}' reached its data limit and was revoked.",
            OutlineServerId = key.OutlineServerId,
            OutlineAccessKeyId = key.Id
        });
        db.OutlineAccessKeys.Remove(key);
    }
}
