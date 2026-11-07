using CentralVpnController.Api.Authentication;
using CentralVpnController.Api.Models;
using CentralVpnController.Api.Services;
using CentralVpnController.Application.Outline;
using CentralVpnController.Application.Outline.Models;
using CentralVpnController.Application.Security;
using CentralVpnController.Domain;
using CentralVpnController.Infrastructure.Persistence;
using CentralVpnController.Infrastructure.Usage;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CentralVpnController.Api.Controllers;

[ApiController]
[Route("api/outline-servers/{serverId:guid}/access-keys")]
[Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.AuthenticationScheme)]
public sealed class OutlineAccessKeysController : ControllerBase
{
    private readonly ApplicationDbContext _db;
    private readonly ISecretEncryptionService _encryption;
    private readonly IOutlineManagementClient _outlineClient;
    private readonly ILogger<OutlineAccessKeysController> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly UsageTrackingService _usage;
    private readonly AccessKeyResponseFactory _responseFactory;

    public OutlineAccessKeysController(
        ApplicationDbContext db,
        ISecretEncryptionService encryption,
        IOutlineManagementClient outlineClient,
        ILogger<OutlineAccessKeysController> logger,
        TimeProvider? timeProvider = null,
        UsageTrackingService? usage = null,
        AccessKeyResponseFactory? responseFactory = null)
    {
        _db = db;
        _encryption = encryption;
        _outlineClient = outlineClient;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _usage = usage ?? new UsageTrackingService(db);
        _responseFactory = responseFactory ?? new AccessKeyResponseFactory(encryption, db, _timeProvider);
    }

    [HttpPost]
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
            _responseFactory.CreateResponse(entity, remote.AccessUrl));
    }

    [HttpGet]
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

        var keyIds = keys.Select(x => x.Id).ToList();
        var usageMap = await _db.OutlineAccessKeyUsages
            .AsNoTracking()
            .Where(x => keyIds.Contains(x.OutlineAccessKeyId))
            .ToDictionaryAsync(x => x.OutlineAccessKeyId, x => x.TotalBytesTransferred, cancellationToken);

        try
        {
            return Ok(keys.Select(x => _responseFactory.CreateResponse(x, usageMap)).ToList());
        }
        catch (OutlineAccessKeySecretException)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "An access key credential could not be used." });
        }
    }

    [HttpGet("{id:guid}")]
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
            return Ok(_responseFactory.CreateResponse(key));
        }
        catch (OutlineAccessKeySecretException)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "The access key credential could not be used." });
        }
    }

    [HttpGet("{id:guid}/usage")]
    public async Task<ActionResult<OutlineAccessKeyUsageResponse>> GetAccessKeyUsage(
        Guid serverId, Guid id, CancellationToken cancellationToken)
    {
        var key = await _db.OutlineAccessKeys.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == id && x.OutlineServerId == serverId, cancellationToken);
        if (key is null) return NotFound();
        var usage = await _usage.GetLatestAsync(id, cancellationToken);
        var bytes = usage?.TotalBytesTransferred ?? 0;
        return Ok(new OutlineAccessKeyUsageResponse(id, bytes, key.DataLimitBytes,
            key.DataLimitBytes is null ? null : Math.Max(key.DataLimitBytes.Value - bytes, 0)));
    }

    [HttpPut("{id:guid}/expiration")]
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

        if (!_responseFactory.IsEffectivelyActive(key))
        {
            return Conflict(new { error = "An expired access key cannot be reactivated." });
        }

        if (!TryNormalizeExpiration(request.ExpiresAt, out var expiresAt, out var expirationError))
        {
            return BadRequest(new { error = expirationError });
        }

        key.ExpiresAt = expiresAt;
        await _db.SaveChangesAsync(cancellationToken);
        return Ok(_responseFactory.CreateResponse(key));
    }

    [HttpPut("{id:guid}/data-limit")]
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

        if (!_responseFactory.IsEffectivelyActive(key))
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
        return Ok(_responseFactory.CreateResponse(key));
    }

    [HttpDelete("{id:guid}")]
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
}
