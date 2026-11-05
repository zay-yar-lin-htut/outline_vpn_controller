using CentralVpnController.Application.Outline;
using CentralVpnController.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CentralVpnController.Infrastructure.Expiration;

public sealed class AccessKeyExpirationService : BackgroundService
{
    private const int BatchSize = 100;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _timeProvider;
    private readonly IOptions<AccessKeyExpirationOptions> _options;
    private readonly ILogger<AccessKeyExpirationService> _logger;

    public AccessKeyExpirationService(
        IServiceScopeFactory scopeFactory,
        TimeProvider timeProvider,
        IOptions<AccessKeyExpirationOptions> options,
        ILogger<AccessKeyExpirationService> logger)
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
            try
            {
                await ProcessExpiredKeysAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "The access key expiration cycle failed.");
            }
        }
    }

    public async Task<int> ProcessExpiredKeysAsync(CancellationToken cancellationToken = default)
    {
        var processed = new HashSet<Guid>();
        var revokedCount = 0;

        while (true)
        {
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            await using var queryScope = _scopeFactory.CreateAsyncScope();
            var db = queryScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var candidates = await db.OutlineAccessKeys
                .AsNoTracking()
                .Where(x => x.IsActive && x.ExpiresAt != null && x.ExpiresAt <= now && !processed.Contains(x.Id))
                .OrderBy(x => x.ExpiresAt)
                .Select(x => new ExpiredAccessKey(x.Id, x.OutlineServerId, x.OutlineAccessKeyId))
                .Take(BatchSize)
                .ToListAsync(cancellationToken);

            if (candidates.Count == 0)
            {
                return revokedCount;
            }

            foreach (var candidate in candidates)
            {
                processed.Add(candidate.Id);
                if (await TryRevokeAsync(candidate, cancellationToken))
                {
                    revokedCount++;
                }
            }

            if (candidates.Count < BatchSize)
            {
                return revokedCount;
            }
        }
    }

    private async Task<bool> TryRevokeAsync(ExpiredAccessKey candidate, CancellationToken cancellationToken)
    {
        _logger.LogInformation(
            "Access key {AccessKeyId} expired; attempting remote revocation for Outline server {OutlineServerId}.",
            candidate.Id,
            candidate.OutlineServerId);

        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var client = scope.ServiceProvider.GetRequiredService<IOutlineManagementClient>();
            try
            {
                await client.DeleteAccessKeyAsync(
                    candidate.OutlineServerId,
                    candidate.OutlineAccessKeyId,
                    cancellationToken);
                _logger.LogInformation("Remote revocation succeeded for access key {AccessKeyId}.", candidate.Id);
            }
            catch (OutlineApiException exception)
                when (exception.StatusCode == 404)
            {
                _logger.LogInformation("Remote access key {AccessKeyId} was already absent.", candidate.Id);
            }
            catch (Exception exception) when (exception is OutlineApiException
                                               or OutlineServerNotFoundException
                                               or OutlineServerInactiveException
                                               or OutlineCredentialException
                                               or OutlineNetworkException)
            {
                _logger.LogWarning(
                    exception,
                    "Remote revocation failed for expired access key {AccessKeyId} on Outline server {OutlineServerId}; it will be retried.",
                    candidate.Id,
                    candidate.OutlineServerId);
                return false;
            }

            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var key = await db.OutlineAccessKeys.SingleOrDefaultAsync(x => x.Id == candidate.Id, cancellationToken);
            if (key is null || !key.IsActive)
            {
                return key is not null;
            }

            key.IsActive = false;
            key.UserId = null;
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                exception,
                "Local expiration update failed for access key {AccessKeyId}; it will be retried.",
                candidate.Id);
            return false;
        }
    }

    private sealed record ExpiredAccessKey(Guid Id, Guid OutlineServerId, string OutlineAccessKeyId);
}
