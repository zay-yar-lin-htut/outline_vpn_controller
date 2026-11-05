using CentralVpnController.Domain;
using CentralVpnController.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CentralVpnController.Infrastructure.Usage;

public sealed class UsageTrackingService(ApplicationDbContext db)
{
    public Task<OutlineAccessKeyUsage?> GetLatestAsync(Guid accessKeyId, CancellationToken cancellationToken = default) =>
        db.OutlineAccessKeyUsages.AsNoTracking()
            .Where(x => x.OutlineAccessKeyId == accessKeyId)
            .OrderByDescending(x => x.RecordedAt)
            .ThenByDescending(x => x.Id)
            .FirstOrDefaultAsync(cancellationToken);

    public static long RemainingBytes(long? limit, long usage) =>
        limit is null ? 0 : Math.Max(limit.Value - usage, 0);
}
