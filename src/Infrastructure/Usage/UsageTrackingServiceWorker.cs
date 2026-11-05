using CentralVpnController.Application.Outline;
using CentralVpnController.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CentralVpnController.Infrastructure.Usage;

public sealed class UsageTrackingServiceWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _timeProvider;
    private readonly IOptions<UsageTrackingOptions> _options;
    private readonly ILogger<UsageTrackingServiceWorker> _logger;

    public UsageTrackingServiceWorker(IServiceScopeFactory scopeFactory, TimeProvider timeProvider,
        IOptions<UsageTrackingOptions> options, ILogger<UsageTrackingServiceWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _timeProvider = timeProvider;
        _options = options;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_options.Value.PollingInterval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await CollectUsageAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception) { _logger.LogError(exception, "The usage collection cycle failed."); }
        }
    }

    public async Task<int> CollectUsageAsync(CancellationToken cancellationToken = default)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var client = scope.ServiceProvider.GetRequiredService<IOutlineManagementClient>();
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var candidates = await db.OutlineAccessKeys.AsNoTracking()
            .Where(x => x.IsActive && x.OutlineServer.IsActive &&
                        (!x.ExpiresAt.HasValue || x.ExpiresAt > now))
            .Select(x => new Candidate(x.Id, x.OutlineServerId, x.OutlineAccessKeyId))
            .ToListAsync(cancellationToken);
        var collected = 0;

        foreach (var candidate in candidates)
        {
            try
            {
                var bytes = await client.GetAccessKeyUsageAsync(candidate.ServerId, candidate.OutlineId, cancellationToken);
                if (bytes < 0) { _logger.LogWarning("Outline returned negative usage for access key {AccessKeyId}.", candidate.Id); continue; }
                var latest = await db.OutlineAccessKeyUsages.AsNoTracking()
                    .Where(x => x.OutlineAccessKeyId == candidate.Id)
                    .OrderByDescending(x => x.RecordedAt).ThenByDescending(x => x.Id)
                    .FirstOrDefaultAsync(cancellationToken);
                if (latest?.BytesTransferred == bytes) continue;
                db.OutlineAccessKeyUsages.Add(new Domain.OutlineAccessKeyUsage
                {
                    OutlineAccessKeyId = candidate.Id,
                    BytesTransferred = bytes,
                    RecordedAt = _timeProvider.GetUtcNow().UtcDateTime
                });
                await db.SaveChangesAsync(cancellationToken);
                collected++;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Usage collection failed for access key {AccessKeyId} on Outline server {OutlineServerId}; it will be retried.", candidate.Id, candidate.ServerId);
            }
        }
        return collected;
    }

    private sealed record Candidate(Guid Id, Guid ServerId, string OutlineId);
}
