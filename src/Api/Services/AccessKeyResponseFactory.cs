using System.Security.Cryptography;
using CentralVpnController.Api.Models;
using CentralVpnController.Application.Outline;
using CentralVpnController.Application.Security;
using CentralVpnController.Domain;
using CentralVpnController.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CentralVpnController.Api.Services;

public sealed class AccessKeyResponseFactory(
    ISecretEncryptionService encryption,
    ApplicationDbContext db,
    TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public OutlineAccessKeyResponse CreateResponse(
        OutlineAccessKey key,
        string? knownAccessUrl = null,
        IReadOnlyDictionary<Guid, long>? usageMap = null)
    {
        var isActive = IsEffectivelyActive(key);
        var accessUrl = isActive
            ? knownAccessUrl ?? DecryptAccessUrl(key)
            : null;

        long bytes = 0;
        if (usageMap is not null)
        {
            usageMap.TryGetValue(key.Id, out bytes);
        }
        else
        {
            var usage = db.OutlineAccessKeyUsages.AsNoTracking()
                .FirstOrDefault(x => x.OutlineAccessKeyId == key.Id);
            bytes = usage?.TotalBytesTransferred ?? 0;
        }

        return new OutlineAccessKeyResponse(
            key.Id,
            key.OutlineServerId,
            key.OutlineAccessKeyId,
            key.Name,
            accessUrl,
            isActive,
            key.ExpiresAt,
            key.DataLimitBytes,
            bytes,
            key.DataLimitBytes is null ? null : Math.Max(key.DataLimitBytes.Value - bytes, 0),
            key.CreatedAt,
            key.UpdatedAt);
    }

    public OutlineAccessKeyResponse CreateResponse(
        OutlineAccessKey key,
        IReadOnlyDictionary<Guid, long> usageMap) =>
        CreateResponse(key, null, usageMap);

    public bool IsEffectivelyActive(OutlineAccessKey key) =>
        key.IsActive && (!key.ExpiresAt.HasValue || key.ExpiresAt.Value > _timeProvider.GetUtcNow().UtcDateTime);

    public string DecryptAccessUrl(OutlineAccessKey key)
    {
        try
        {
            return encryption.Decrypt(key.AccessUrlEncrypted);
        }
        catch (Exception exception) when (exception is CryptographicException or InvalidOperationException or ArgumentException)
        {
            throw new OutlineAccessKeySecretException(key.Id, exception);
        }
    }
}
