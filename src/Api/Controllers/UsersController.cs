using CentralVpnController.Api.Authentication;
using CentralVpnController.Api.Models;
using CentralVpnController.Api.Services;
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
    private readonly AccessKeyResponseFactory _responseFactory;

    public UsersController(
        ApplicationDbContext db,
        ISecretEncryptionService encryption,
        TimeProvider? timeProvider = null,
        AccessKeyResponseFactory? responseFactory = null)
    {
        _db = db;
        _encryption = encryption;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _responseFactory = responseFactory ?? new AccessKeyResponseFactory(encryption, db, _timeProvider);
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

        if (!_responseFactory.IsEffectivelyActive(accessKey))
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
                return Ok(_responseFactory.CreateResponse(accessKey));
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
            return Ok(_responseFactory.CreateResponse(accessKey));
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

        var keyIds = keys.Select(x => x.Id).ToList();
        var usageMap = await _db.OutlineAccessKeyUsages.AsNoTracking()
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

    private static UserResponse ToUserResponse(User user) =>
        new(user.Id, user.ExternalId, user.DisplayName, user.IsActive, user.CreatedAt, user.UpdatedAt);
}
