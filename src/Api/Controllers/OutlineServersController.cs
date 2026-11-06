using CentralVpnController.Api.Authentication;
using CentralVpnController.Application.Outline;
using CentralVpnController.Application.Outline.Models;
using CentralVpnController.Application.Security;
using CentralVpnController.Domain;
using CentralVpnController.Infrastructure.Persistence;
using CentralVpnController.Infrastructure.Usage;
using CentralVpnController.Infrastructure.Outline;
using CentralVpnController.Infrastructure.Synchronization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Security.Cryptography;

namespace CentralVpnController.Api.Controllers;

[ApiController]
[Route("api/outline-servers")]
[Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.AuthenticationScheme)]
public sealed class OutlineServersController : ControllerBase
{
    private readonly ApplicationDbContext _db;
    private readonly ISecretEncryptionService _encryption;
    private readonly IOutlineManagementClient _outlineClient;
    private readonly ILogger<OutlineServersController> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly UsageTrackingService _usage;
    private readonly AccessKeySynchronizationService? _synchronization;

    public OutlineServersController(
        ApplicationDbContext db,
        ISecretEncryptionService encryption,
        IOutlineManagementClient outlineClient,
        ILogger<OutlineServersController> logger,
        TimeProvider? timeProvider = null,
        UsageTrackingService? usage = null,
        AccessKeySynchronizationService? synchronization = null)
    {
        _db = db;
        _encryption = encryption;
        _outlineClient = outlineClient;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _usage = usage ?? new UsageTrackingService(db);
        _synchronization = synchronization;
    }

    [HttpPost("{serverId:guid}/sync")]
    public async Task<ActionResult<SyncResponse>> Synchronize(
        Guid serverId,
        CancellationToken cancellationToken)
    {
        if (_synchronization is null) return StatusCode(500);
        try
        {
            var changed = await _synchronization.SynchronizeServerAsync(
                serverId, includeUsage: true, cancellationToken);
            return Ok(new SyncResponse(serverId, changed, DateTime.UtcNow));
        }
        catch (OutlineServerNotFoundException) { return NotFound(); }
        catch (OutlineServerInactiveException) { return Conflict(new { error = "The registered Outline server is inactive." }); }
        catch (OutlineCredentialException) { return StatusCode(502, new { error = "The Outline server credential could not be used." }); }
        catch (OutlineNetworkException) { return StatusCode(503, new { error = "The Outline server could not be reached." }); }
        catch (OutlineApiException) { return StatusCode(502, new { error = "The Outline server rejected the synchronization request." }); }
    }

    [HttpPost]
    public async Task<ActionResult<OutlineServerResponse>> Register(
        RegisterOutlineServerRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryValidateName(request.Name, out var nameError))
        {
            return BadRequest(new { error = nameError });
        }

        var name = request.Name!.Trim();

        if (!TryNormalizeHttpsUrl(request.ServerUrl, out var serverUrl, out var normalizedUrl))
        {
            return BadRequest(new { error = "ServerUrl must be a valid absolute HTTPS URL." });
        }

        if (string.IsNullOrWhiteSpace(request.ManagementApiKey))
        {
            return BadRequest(new { error = "ManagementApiKey is required." });
        }

        if (request.CertificateSha256 is not null &&
            !OutlineCertificatePin.TryNormalize(request.CertificateSha256, out _))
        {
            return BadRequest(new { error = "CertificateSha256 must be a SHA-256 certificate fingerprint (64 hexadecimal characters)." });
        }

        if (await _db.OutlineServers.AnyAsync(x => x.NormalizedServerUrl == normalizedUrl, cancellationToken))
        {
            return Conflict(new { error = "An Outline server with this URL is already registered." });
        }

        var entity = new OutlineServer
        {
            Name = name,
            ServerUrl = serverUrl,
            NormalizedServerUrl = normalizedUrl,
            ManagementApiKeyEncrypted = _encryption.Encrypt(request.ManagementApiKey),
            CertificateSha256 = request.CertificateSha256 is null ? null : OutlineCertificatePin.Normalize(request.CertificateSha256),
            IsActive = true
        };

        _db.OutlineServers.Add(entity);
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return Conflict(new { error = "An Outline server with this URL is already registered." });
        }

        return Created($"/api/outline-servers/{entity.Id}", ToResponse(entity));
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<OutlineServerResponse>>> List(CancellationToken cancellationToken)
    {
        var servers = await _db.OutlineServers
            .AsNoTracking()
            .OrderBy(x => x.Name)
            .Select(x => new OutlineServerResponse(
                x.Id, x.Name, x.ServerUrl, x.IsActive, x.CreatedAt, x.UpdatedAt))
            .ToListAsync(cancellationToken);

        return Ok(servers);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<OutlineServerResponse>> Get(Guid id, CancellationToken cancellationToken)
    {
        var server = await _db.OutlineServers
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

        return server is null ? NotFound() : Ok(ToResponse(server));
    }

    [HttpPost("{id:guid}/deactivate")]
    public Task<ActionResult<OutlineServerResponse>> Deactivate(Guid id, CancellationToken cancellationToken) =>
        SetActive(id, false, cancellationToken);

    [HttpPost("{id:guid}/activate")]
    public Task<ActionResult<OutlineServerResponse>> Activate(Guid id, CancellationToken cancellationToken) =>
        SetActive(id, true, cancellationToken);

    [HttpPut("{id:guid}/credential")]
    public async Task<ActionResult<OutlineServerResponse>> UpdateCredential(
        Guid id,
        UpdateOutlineCredentialRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.ManagementApiKey))
        {
            return BadRequest(new { error = "ManagementApiKey is required." });
        }

        var server = await _db.OutlineServers.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (server is null)
        {
            return NotFound();
        }

        server.ManagementApiKeyEncrypted = _encryption.Encrypt(request.ManagementApiKey);
        if (request.CertificateSha256 is not null)
        {
            if (!OutlineCertificatePin.TryNormalize(request.CertificateSha256, out var certificateSha256))
            {
                return BadRequest(new { error = "CertificateSha256 must be a SHA-256 certificate fingerprint (64 hexadecimal characters)." });
            }

            server.CertificateSha256 = certificateSha256;
        }
        await _db.SaveChangesAsync(cancellationToken);
        return Ok(ToResponse(server));
    }

    [HttpGet("{id:guid}/info")]
    public async Task<ActionResult<OutlineServerInfoDto>> GetInfo(
        Guid id,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _outlineClient.GetServerInfoAsync(id, cancellationToken));
        }
        catch (OutlineServerNotFoundException)
        {
            return NotFound();
        }
        catch (OutlineServerInactiveException)
        {
            return Conflict(new { error = "The registered Outline server is inactive." });
        }
        catch (OutlineCredentialException)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "The Outline server credential could not be used." });
        }
        catch (OutlineNetworkException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "The registered Outline server could not be reached." });
        }
        catch (OutlineApiException)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "The registered Outline server returned an unusable response." });
        }
    }

    [HttpPost("{serverId:guid}/access-keys")]
    public async Task<ActionResult<OutlineAccessKeyResponse>> CreateAccessKey(
        Guid serverId,
        CreateAccessKeyRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 200)
        {
            return BadRequest(new { error = "Name is required and must be 200 characters or fewer." });
        }

        if (!TryNormalizeExpiration(request.ExpiresAt, out var expiresAt, out var expirationError))
        {
            return BadRequest(new { error = expirationError });
        }

        if (!TryValidateDataLimit(request.DataLimitBytes, out var dataLimitError))
        {
            return BadRequest(new { error = dataLimitError });
        }

        OutlineAccessKeyDto remote;
        try
        {
            remote = await _outlineClient.CreateAccessKeyAsync(
                serverId,
                new OutlineAccessKeyCreateRequest(
                    request.Name.Trim(),
                    request.DataLimitBytes.HasValue
                        ? new OutlineDataLimitRequest(request.DataLimitBytes.Value)
                        : null),
                cancellationToken);
        }
        catch (Exception exception) when (exception is OutlineServerNotFoundException or OutlineServerInactiveException)
        {
            return exception is OutlineServerNotFoundException ? NotFound() : Conflict(new { error = "The registered Outline server is inactive." });
        }
        catch (OutlineCredentialException)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "The Outline server credential could not be used." });
        }
        catch (OutlineNetworkException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "The registered Outline server could not be reached." });
        }
        catch (OutlineApiException)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "The Outline server rejected the access key request." });
        }

        if (string.IsNullOrWhiteSpace(remote.Id) || string.IsNullOrWhiteSpace(remote.AccessUrl))
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "The Outline server returned an invalid access key." });
        }

        var entity = new OutlineAccessKey
        {
            OutlineServerId = serverId,
            OutlineAccessKeyId = remote.Id,
            Name = request.Name.Trim(),
            IsActive = true,
            ExpiresAt = expiresAt,
            DataLimitBytes = request.DataLimitBytes
        };

        try
        {
            entity.AccessUrlEncrypted = _encryption.Encrypt(remote.AccessUrl);
            _db.OutlineAccessKeys.Add(entity);
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Could not persist access key {OutlineAccessKeyId} for server {OutlineServerId}; attempting compensation.", remote.Id, serverId);
            try
            {
                await _outlineClient.DeleteAccessKeyAsync(serverId, remote.Id, CancellationToken.None);
            }
            catch (Exception compensationException)
            {
                _logger.LogError(compensationException, "Could not compensate remote access key {OutlineAccessKeyId} for server {OutlineServerId}.", remote.Id, serverId);
            }

            return StatusCode(StatusCodes.Status500InternalServerError, new { error = "The access key could not be stored." });
        }

        return Created(
            $"/api/outline-servers/{serverId}/access-keys/{entity.Id}",
            ToAccessKeyResponse(entity, remote.AccessUrl));
    }

    [HttpGet("{serverId:guid}/access-keys")]
    public async Task<ActionResult<IReadOnlyList<OutlineAccessKeyResponse>>> ListAccessKeys(
        Guid serverId,
        CancellationToken cancellationToken)
    {
        if (!await _db.OutlineServers.AsNoTracking().AnyAsync(x => x.Id == serverId, cancellationToken))
        {
            return NotFound();
        }

        var keys = await _db.OutlineAccessKeys
            .AsNoTracking()
            .Where(x => x.OutlineServerId == serverId)
            .OrderBy(x => x.Name)
            .ToListAsync(cancellationToken);

        try
        {
            return Ok(keys.Select(x => ToAccessKeyResponse(x)).ToList());
        }
        catch (OutlineAccessKeySecretException)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "An access key credential could not be used." });
        }
    }

    [HttpGet("{serverId:guid}/access-keys/{id:guid}")]
    public async Task<ActionResult<OutlineAccessKeyResponse>> GetAccessKey(
        Guid serverId,
        Guid id,
        CancellationToken cancellationToken)
    {
        var key = await _db.OutlineAccessKeys.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == id && x.OutlineServerId == serverId, cancellationToken);
        if (key is null)
        {
            return NotFound();
        }

        try
        {
            return Ok(ToAccessKeyResponse(key));
        }
        catch (OutlineAccessKeySecretException)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "The access key credential could not be used." });
        }
    }

    [HttpGet("{serverId:guid}/access-keys/{id:guid}/usage")]
    public async Task<ActionResult<OutlineAccessKeyUsageResponse>> GetAccessKeyUsage(
        Guid serverId, Guid id, CancellationToken cancellationToken)
    {
        var key = await _db.OutlineAccessKeys.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == id && x.OutlineServerId == serverId, cancellationToken);
        if (key is null) return NotFound();
        var usage = await _usage.GetLatestAsync(id, cancellationToken);
        var bytes = usage?.BytesTransferred ?? 0;
        return Ok(new OutlineAccessKeyUsageResponse(id, bytes, key.DataLimitBytes,
            key.DataLimitBytes is null ? null : Math.Max(key.DataLimitBytes.Value - bytes, 0), usage?.RecordedAt));
    }

    [HttpPut("{serverId:guid}/access-keys/{id:guid}/expiration")]
    public async Task<ActionResult<OutlineAccessKeyResponse>> UpdateAccessKeyExpiration(
        Guid serverId,
        Guid id,
        UpdateAccessKeyExpirationRequest request,
        CancellationToken cancellationToken)
    {
        var key = await _db.OutlineAccessKeys
            .SingleOrDefaultAsync(x => x.Id == id && x.OutlineServerId == serverId, cancellationToken);
        if (key is null)
        {
            return NotFound();
        }

        if (!key.IsActive)
        {
            return Conflict(new { error = "An inactive access key cannot be reactivated." });
        }

        if (!IsEffectivelyActive(key))
        {
            return Conflict(new { error = "An expired access key cannot be reactivated." });
        }

        if (!TryNormalizeExpiration(request.ExpiresAt, out var expiresAt, out var expirationError))
        {
            return BadRequest(new { error = expirationError });
        }

        key.ExpiresAt = expiresAt;
        await _db.SaveChangesAsync(cancellationToken);
        return Ok(ToAccessKeyResponse(key));
    }

    [HttpPut("{serverId:guid}/access-keys/{id:guid}/data-limit")]
    public async Task<ActionResult<OutlineAccessKeyResponse>> UpdateAccessKeyDataLimit(
        Guid serverId,
        Guid id,
        UpdateAccessKeyDataLimitRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryValidateDataLimit(request.DataLimitBytes, out var dataLimitError))
        {
            return BadRequest(new { error = dataLimitError });
        }

        var key = await _db.OutlineAccessKeys
            .SingleOrDefaultAsync(x => x.Id == id && x.OutlineServerId == serverId, cancellationToken);
        if (key is null)
        {
            return NotFound();
        }

        if (!IsEffectivelyActive(key))
        {
            return Conflict(new { error = "An inactive or expired access key cannot be changed." });
        }

        try
        {
            if (request.DataLimitBytes.HasValue)
            {
                await _outlineClient.SetAccessKeyDataLimitAsync(
                    serverId,
                    key.OutlineAccessKeyId,
                    request.DataLimitBytes.Value,
                    cancellationToken);
            }
            else
            {
                await _outlineClient.RemoveAccessKeyDataLimitAsync(
                    serverId,
                    key.OutlineAccessKeyId,
                    cancellationToken);
            }

        }
        catch (OutlineServerNotFoundException)
        {
            return NotFound();
        }
        catch (OutlineServerInactiveException)
        {
            return Conflict(new { error = "The registered Outline server is inactive." });
        }
        catch (OutlineCredentialException)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "The Outline server credential could not be used." });
        }
        catch (OutlineNetworkException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "The Outline server could not be reached." });
        }
        catch (OutlineApiException exception) when (exception.StatusCode == StatusCodes.Status404NotFound)
        {
            return NotFound();
        }
        catch (OutlineApiException)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "The Outline server rejected the data limit request." });
        }

        key.DataLimitBytes = request.DataLimitBytes;
        await _db.SaveChangesAsync(cancellationToken);
        return Ok(ToAccessKeyResponse(key));
    }

    [HttpDelete("{serverId:guid}/access-keys/{id:guid}")]
    public async Task<IActionResult> DeleteAccessKey(
        Guid serverId,
        Guid id,
        CancellationToken cancellationToken)
    {
        var key = await _db.OutlineAccessKeys
            .SingleOrDefaultAsync(x => x.Id == id && x.OutlineServerId == serverId, cancellationToken);
        if (key is null)
        {
            return NotFound();
        }

        if (!key.IsActive)
        {
            return NoContent();
        }

        try
        {
            await _outlineClient.DeleteAccessKeyAsync(serverId, key.OutlineAccessKeyId, cancellationToken);
        }
        catch (OutlineApiException exception) when (exception.StatusCode == StatusCodes.Status404NotFound)
        {
            // The remote key is already absent, so the local record can be made inactive.
        }
        catch (OutlineServerNotFoundException)
        {
            return NotFound();
        }
        catch (OutlineServerInactiveException)
        {
            return Conflict(new { error = "The registered Outline server is inactive." });
        }
        catch (OutlineCredentialException)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "The Outline server credential could not be used." });
        }
        catch (OutlineNetworkException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "The Outline server could not be reached." });
        }
        catch (OutlineApiException)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "The Outline server rejected the access key request." });
        }

        key.IsActive = false;
        key.UserId = null;
        await _db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    private async Task<ActionResult<OutlineServerResponse>> SetActive(
        Guid id,
        bool isActive,
        CancellationToken cancellationToken)
    {
        var server = await _db.OutlineServers.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (server is null)
        {
            return NotFound();
        }

        server.IsActive = isActive;
        await _db.SaveChangesAsync(cancellationToken);
        return Ok(ToResponse(server));
    }

    private static bool TryValidateName(string? value, out string? error)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            error = "Name is required.";
            return false;
        }

        if (value.Trim().Length > 200)
        {
            error = "Name must be 200 characters or fewer.";
            return false;
        }

        error = null;
        return true;
    }

    private static bool TryValidateDataLimit(long? value, out string? error)
    {
        if (value is <= 0)
        {
            error = "DataLimitBytes must be a positive integer or null.";
            return false;
        }

        error = null;
        return true;
    }

    private static bool TryNormalizeHttpsUrl(
        string? value,
        out string serverUrl,
        out string normalizedUrl)
    {
        serverUrl = string.Empty;
        normalizedUrl = string.Empty;

        if (!Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps ||
            string.IsNullOrWhiteSpace(uri.Host))
        {
            return false;
        }

        serverUrl = uri.AbsoluteUri.TrimEnd('/');
        normalizedUrl = uri.GetComponents(
                UriComponents.SchemeAndServer | UriComponents.PathAndQuery,
                UriFormat.UriEscaped)
            .TrimEnd('/')
            .ToLowerInvariant();
        return true;
    }

    private static OutlineServerResponse ToResponse(OutlineServer server) =>
        new(server.Id, server.Name, server.ServerUrl, server.IsActive, server.CreatedAt, server.UpdatedAt);

    private OutlineAccessKeyResponse ToAccessKeyResponse(OutlineAccessKey key, string? knownAccessUrl = null)
    {
        var isActive = IsEffectivelyActive(key);
        var accessUrl = isActive
            ? knownAccessUrl ?? DecryptAccessUrl(key)
            : null;
        var usage = _db.OutlineAccessKeyUsages.AsNoTracking()
            .Where(x => x.OutlineAccessKeyId == key.Id)
            .OrderByDescending(x => x.RecordedAt).ThenByDescending(x => x.Id).FirstOrDefault();
        var bytes = usage?.BytesTransferred ?? 0;
        return new(key.Id, key.OutlineServerId, key.OutlineAccessKeyId, key.Name, accessUrl, isActive, key.ExpiresAt, key.DataLimitBytes,
            bytes, key.DataLimitBytes is null ? null : Math.Max(key.DataLimitBytes.Value - bytes, 0), key.CreatedAt, key.UpdatedAt);
    }

    private bool IsEffectivelyActive(OutlineAccessKey key) =>
        key.IsActive && (!key.ExpiresAt.HasValue || key.ExpiresAt.Value > _timeProvider.GetUtcNow().UtcDateTime);

    private bool TryNormalizeExpiration(
        DateTimeOffset? value,
        out DateTime? expiresAt,
        out string? error)
    {
        if (!value.HasValue)
        {
            expiresAt = null;
            error = null;
            return true;
        }

        var utc = value.Value.UtcDateTime;
        if (utc <= _timeProvider.GetUtcNow().UtcDateTime)
        {
            expiresAt = null;
            error = "ExpiresAt must be a future UTC timestamp.";
            return false;
        }

        expiresAt = utc;
        error = null;
        return true;
    }

    private string DecryptAccessUrl(OutlineAccessKey key)
    {
        try
        {
            return _encryption.Decrypt(key.AccessUrlEncrypted);
        }
        catch (Exception exception) when (exception is CryptographicException or InvalidOperationException or ArgumentException)
        {
            throw new OutlineAccessKeySecretException(key.Id, exception);
        }
    }
}

public sealed record RegisterOutlineServerRequest(
    string? Name,
    string? ServerUrl,
    string? ManagementApiKey,
    string? CertificateSha256 = null);

public sealed record UpdateOutlineCredentialRequest(string? ManagementApiKey, string? CertificateSha256 = null);

public sealed record CreateAccessKeyRequest(
    string? Name,
    DateTimeOffset? ExpiresAt = null,
    long? DataLimitBytes = null);

public sealed record UpdateAccessKeyExpirationRequest(DateTimeOffset? ExpiresAt);

public sealed record UpdateAccessKeyDataLimitRequest(long? DataLimitBytes);

public sealed record OutlineServerResponse(
    Guid Id,
    string Name,
    string ServerUrl,
    bool IsActive,
    DateTime CreatedAt,
    DateTime UpdatedAt);

public sealed record OutlineAccessKeyResponse(
    Guid Id,
    Guid OutlineServerId,
    string OutlineAccessKeyId,
    string Name,
    string? AccessUrl,
    bool IsActive,
    DateTime? ExpiresAt,
    long? DataLimitBytes,
    long BytesTransferred,
    long? RemainingBytes,
    DateTime CreatedAt,
    DateTime UpdatedAt);

public sealed record OutlineAccessKeyUsageResponse(
    Guid AccessKeyId,
    long BytesTransferred,
    long? DataLimitBytes,
    long? RemainingBytes,
    DateTime? RecordedAt);

public sealed record SyncResponse(Guid ServerId, int Changed, DateTime SynchronizedAt);
