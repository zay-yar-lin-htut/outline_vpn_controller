using System.Security.Claims;
using System.Text.Encodings.Web;
using CentralVpnController.Application.Security;
using CentralVpnController.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace CentralVpnController.Api.Authentication;

public sealed class ApiKeyAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    private const string NegativeCachePrefix = "invalid_apikey_";
    private const string ValidCachePrefix = "valid_apikey_";

    private readonly ApplicationDbContext _db;
    private readonly IApiKeySecretService _secrets;
    private readonly IMemoryCache _cache;

    public ApiKeyAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        ApplicationDbContext db,
        IApiKeySecretService secrets,
        IMemoryCache cache)
        : base(options, logger, encoder)
    {
        _db = db;
        _secrets = secrets;
        _cache = cache;
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(ApiKeyAuthenticationDefaults.HeaderName, out var headerValue) ||
            string.IsNullOrWhiteSpace(headerValue))
        {
            return AuthenticateResult.NoResult();
        }

        var rawKey = headerValue.ToString();

        if (_cache.TryGetValue(NegativeCachePrefix + rawKey, out _))
        {
            return AuthenticateResult.Fail("Invalid API key.");
        }

        if (_cache.TryGetValue(ValidCachePrefix + rawKey, out Guid cachedKeyId))
        {
            var cachedKey = await _db.ApiKeys
                .SingleOrDefaultAsync(apiKey => apiKey.Id == cachedKeyId && apiKey.IsActive, Context.RequestAborted);

            if (cachedKey is null)
            {
                _cache.Remove(ValidCachePrefix + rawKey);
                return AuthenticateResult.Fail("Invalid API key.");
            }

            if (cachedKey.LastUsedAt is null || DateTime.UtcNow - cachedKey.LastUsedAt.Value > TimeSpan.FromMinutes(1))
            {
                cachedKey.LastUsedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync(Context.RequestAborted);
            }

            return Success(cachedKey);
        }

        var activeKeys = await _db.ApiKeys
            .Where(apiKey => apiKey.IsActive)
            .ToListAsync(Context.RequestAborted);

        var matchingKey = activeKeys.FirstOrDefault(apiKey => _secrets.Verify(rawKey, apiKey.KeyHash));
        if (matchingKey is null)
        {
            _cache.Set(NegativeCachePrefix + rawKey, true, TimeSpan.FromSeconds(5));
            return AuthenticateResult.Fail("Invalid API key.");
        }

        _cache.Set(ValidCachePrefix + rawKey, matchingKey.Id, new MemoryCacheEntryOptions
        {
            SlidingExpiration = TimeSpan.FromMinutes(15)
        });

        matchingKey.LastUsedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(Context.RequestAborted);

        return Success(matchingKey);
    }

    private static AuthenticateResult Success(Domain.ApiKey key)
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, key.Id.ToString()),
            new Claim(ClaimTypes.Name, key.Name)
        };
        var identity = new ClaimsIdentity(claims, ApiKeyAuthenticationDefaults.AuthenticationScheme);
        return AuthenticateResult.Success(new AuthenticationTicket(
            new ClaimsPrincipal(identity),
            ApiKeyAuthenticationDefaults.AuthenticationScheme));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }
}
