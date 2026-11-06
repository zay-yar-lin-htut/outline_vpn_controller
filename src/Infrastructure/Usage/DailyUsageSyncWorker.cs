using CentralVpnController.Infrastructure.Persistence;
using CentralVpnController.Infrastructure.Synchronization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CentralVpnController.Infrastructure.Usage;

public sealed class DailyUsageSyncWorker(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    IOptions<DailyUsageSyncOptions> options,
    ILogger<DailyUsageSyncWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = GetDelayUntilNextRun(timeProvider.GetUtcNow());
            await Task.Delay(delay, stoppingToken);

            try
            {
                await SynchronizeAllAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "The daily usage synchronization cycle failed.");
            }
        }
    }

    public async Task<int> SynchronizeAllAsync(CancellationToken cancellationToken = default)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sync = scope.ServiceProvider.GetRequiredService<AccessKeySynchronizationService>();
        var serverIds = await db.OutlineServers.AsNoTracking()
            .Where(x => x.IsActive)
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
        var changed = 0;

        foreach (var serverId in serverIds)
        {
            try
            {
                changed += await sync.SynchronizeServerAsync(serverId, true, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Daily usage synchronization failed for server {ServerId}.", serverId);
            }
        }

        return changed;
    }

    private TimeSpan GetDelayUntilNextRun(DateTimeOffset nowUtc)
    {
        var timeZone = ResolveTimeZone(options.Value.TimeZoneId);
        var localNow = TimeZoneInfo.ConvertTime(nowUtc, timeZone);
        if (!TimeSpan.TryParse(options.Value.RunAt, out var runAt)) runAt = new TimeSpan(1, 0, 0);
        runAt = new TimeSpan(runAt.Hours, runAt.Minutes, 0);

        var nextDate = localNow.Date + runAt;
        if (nextDate <= localNow.DateTime) nextDate = nextDate.AddDays(1);
        var nextUtc = TimeZoneInfo.ConvertTimeToUtc(nextDate, timeZone);
        var delay = nextUtc - nowUtc.UtcDateTime;
        return delay > TimeSpan.Zero
            ? delay
            : TimeSpan.FromMinutes(1);
    }

    private static TimeZoneInfo ResolveTimeZone(string id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch (TimeZoneNotFoundException)
        {
            return id.Equals("Asia/Yangon", StringComparison.OrdinalIgnoreCase)
                ? TimeZoneInfo.FindSystemTimeZoneById("Myanmar Standard Time")
                : TimeZoneInfo.Utc;
        }
    }
}
