using System.Security.Claims;
using System.Text.Encodings.Web;
using CentralVpnController.Application.Security;
using CentralVpnController.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CentralVpnController.Api.Authentication;

public sealed class ApiKeyAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    private readonly ApplicationDbContext _db;
    private readonly IApiKeySecretService _secrets;

    public ApiKeyAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        ApplicationDbContext db,
        IApiKeySecretService secrets)
        : base(options, logger, encoder)
    {
        _db = db;
        _secrets = secrets;
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(ApiKeyAuthenticationDefaults.HeaderName, out var headerValue) ||
            string.IsNullOrWhiteSpace(headerValue))
        {
            return AuthenticateResult.NoResult();
        }

        var rawKey = headerValue.ToString();
        var activeKeys = await _db.ApiKeys
            .Where(apiKey => apiKey.IsActive)
            .ToListAsync(Context.RequestAborted);

        var matchingKey = activeKeys.FirstOrDefault(apiKey => _secrets.Verify(rawKey, apiKey.KeyHash));
        if (matchingKey is null)
        {
            return AuthenticateResult.Fail("Invalid API key.");
        }

        matchingKey.LastUsedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(Context.RequestAborted);

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, matchingKey.Id.ToString()),
            new Claim(ClaimTypes.Name, matchingKey.Name)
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
