using System.Security.Cryptography;
using CentralVpnController.Api.Authentication;
using CentralVpnController.Application.Outline;
using CentralVpnController.Application.Security;
using CentralVpnController.Domain;
using CentralVpnController.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CentralVpnController.Api.Controllers;

[ApiController]
[Route("api/users")]
[Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.AuthenticationScheme)]
public sealed class UsersController : ControllerBase
{
    private readonly ApplicationDbContext _db;
    private readonly ISecretEncryptionService _encryption;
    private readonly TimeProvider _timeProvider;

    public UsersController(ApplicationDbContext db, ISecretEncryptionService encryption, TimeProvider timeProvider)
    {
        _db = db;
        _encryption = encryption;
        _timeProvider = timeProvider;
    }

    [HttpPost]
    public async Task<ActionResult<UserResponse>> Create(
        CreateUserRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.ExternalId) || request.ExternalId.Trim().Length > 200)
        {
            return BadRequest(new { error = "ExternalId is required and must be 200 characters or fewer." });
        }

        var displayName = string.IsNullOrWhiteSpace(request.DisplayName)
            ? null
            : request.DisplayName.Trim();
        if (displayName?.Length > 200)
        {
            return BadRequest(new { error = "DisplayName must be 200 characters or fewer." });
        }

        var user = new User
        {
            ExternalId = request.ExternalId.Trim(),
            DisplayName = displayName,
            IsActive = true
        };

        if (await _db.Users.AnyAsync(x => x.ExternalId == user.ExternalId, cancellationToken))
        {
            return Conflict(new { error = "A user with this ExternalId already exists." });
        }

        _db.Users.Add(user);
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return Conflict(new { error = "A user with this ExternalId already exists." });
        }

        return Created($"/api/users/{user.Id}", ToUserResponse(user));
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<UserResponse>>> List(CancellationToken cancellationToken)
    {
        var users = await _db.Users
            .AsNoTracking()
            .OrderBy(x => x.ExternalId)
            .Select(x => new UserResponse(x.Id, x.ExternalId, x.DisplayName, x.IsActive, x.CreatedAt, x.UpdatedAt))
            .ToListAsync(cancellationToken);

        return Ok(users);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<UserResponse>> Get(Guid id, CancellationToken cancellationToken)
    {
        var user = await _db.Users.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        return user is null ? NotFound() : Ok(ToUserResponse(user));
    }

    [HttpPost("{userId:guid}/access-keys/{accessKeyId:guid}")]
    public async Task<ActionResult<OutlineAccessKeyResponse>> AssignAccessKey(
        Guid userId,
        Guid accessKeyId,
        CancellationToken cancellationToken)
    {
        var user = await _db.Users.SingleOrDefaultAsync(x => x.Id == userId, cancellationToken);
        if (user is null)
        {
            return NotFound();
        }

        if (!user.IsActive)
        {
            return Conflict(new { error = "An inactive user cannot receive an access key." });
        }

        var accessKey = await _db.OutlineAccessKeys
            .SingleOrDefaultAsync(x => x.Id == accessKeyId, cancellationToken);
        if (accessKey is null)
        {
            return NotFound();
        }

        if (!IsEffectivelyActive(accessKey))
        {
            return Conflict(new { error = "An inactive access key cannot be assigned." });
        }

        if (accessKey.UserId is not null && accessKey.UserId != userId)
        {
            return Conflict(new { error = "The access key is already assigned to another user." });
        }

        if (accessKey.UserId == userId)
        {
            try
            {
                return Ok(ToAccessKeyResponse(accessKey));
            }
            catch (OutlineAccessKeySecretException)
            {
                return StatusCode(StatusCodes.Status502BadGateway, new { error = "The access key credential could not be used." });
            }
        }

        accessKey.UserId = userId;
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return Conflict(new { error = "The access key could not be assigned." });
        }

        try
        {
            return Ok(ToAccessKeyResponse(accessKey));
        }
        catch (OutlineAccessKeySecretException)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "The access key credential could not be used." });
        }
    }

    [HttpGet("{userId:guid}/access-keys")]
    public async Task<ActionResult<IReadOnlyList<OutlineAccessKeyResponse>>> ListAccessKeys(
        Guid userId,
        CancellationToken cancellationToken)
    {
        if (!await _db.Users.AsNoTracking().AnyAsync(x => x.Id == userId, cancellationToken))
        {
            return NotFound();
        }

        var keys = await _db.OutlineAccessKeys.AsNoTracking()
            .Where(x => x.UserId == userId)
            .OrderBy(x => x.Name)
            .ToListAsync(cancellationToken);

        try
        {
            return Ok(keys.Select(ToAccessKeyResponse).ToList());
        }
        catch (OutlineAccessKeySecretException)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "An access key credential could not be used." });
        }
    }

    [HttpDelete("{userId:guid}/access-keys/{accessKeyId:guid}")]
    public async Task<IActionResult> UnassignAccessKey(
        Guid userId,
        Guid accessKeyId,
        CancellationToken cancellationToken)
    {
        if (!await _db.Users.AsNoTracking().AnyAsync(x => x.Id == userId, cancellationToken))
        {
            return NotFound();
        }

        var accessKey = await _db.OutlineAccessKeys
            .SingleOrDefaultAsync(x => x.Id == accessKeyId && x.UserId == userId, cancellationToken);
        if (accessKey is null)
        {
            return NotFound();
        }

        accessKey.UserId = null;
        await _db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    private OutlineAccessKeyResponse ToAccessKeyResponse(OutlineAccessKey key)
    {
        var isActive = IsEffectivelyActive(key);
        var accessUrl = isActive ? DecryptAccessUrl(key) : null;
        var usage = _db.OutlineAccessKeyUsages.AsNoTracking()
            .Where(x => x.OutlineAccessKeyId == key.Id)
            .OrderByDescending(x => x.RecordedAt).ThenByDescending(x => x.Id).FirstOrDefault();
        var bytes = usage?.BytesTransferred ?? 0;
        return new(key.Id, key.OutlineServerId, key.OutlineAccessKeyId, key.Name, accessUrl, isActive, key.ExpiresAt, key.DataLimitBytes,
            bytes, key.DataLimitBytes is null ? null : Math.Max(key.DataLimitBytes.Value - bytes, 0), key.CreatedAt, key.UpdatedAt);
    }

    private bool IsEffectivelyActive(OutlineAccessKey key) =>
        key.IsActive && (!key.ExpiresAt.HasValue || key.ExpiresAt.Value > _timeProvider.GetUtcNow().UtcDateTime);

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

    private static UserResponse ToUserResponse(User user) =>
        new(user.Id, user.ExternalId, user.DisplayName, user.IsActive, user.CreatedAt, user.UpdatedAt);
}

public sealed record CreateUserRequest(string? ExternalId, string? DisplayName);

public sealed record UserResponse(
    Guid Id,
    string ExternalId,
    string? DisplayName,
    bool IsActive,
    DateTime CreatedAt,
    DateTime UpdatedAt);
