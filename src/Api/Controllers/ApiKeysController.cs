using CentralVpnController.Api.Authentication;
using CentralVpnController.Application.Security;
using CentralVpnController.Domain;
using CentralVpnController.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CentralVpnController.Api.Controllers;

[ApiController]
[Route("api/api-keys")]
[Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.AuthenticationScheme)]
public sealed class ApiKeysController : ControllerBase
{
    private readonly ApplicationDbContext _db;
    private readonly IApiKeySecretService _secrets;

    public ApiKeysController(ApplicationDbContext db, IApiKeySecretService secrets)
    {
        _db = db;
        _secrets = secrets;
    }

    [HttpPost]
    public async Task<ActionResult<CreateApiKeyResponse>> Create(
        CreateApiKeyRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Length > 100)
        {
            return BadRequest(new { error = "Name is required and must be 100 characters or fewer." });
        }

        var rawKey = _secrets.GenerateRawKey();
        var entity = new ApiKey
        {
            Name = request.Name.Trim(),
            KeyHash = _secrets.Hash(rawKey),
            IsActive = true
        };

        _db.ApiKeys.Add(entity);
        await _db.SaveChangesAsync(cancellationToken);

        return Created("/api/api-keys", new CreateApiKeyResponse(
            entity.Id,
            entity.Name,
            rawKey,
            "Store this API key securely. It will not be shown again."));
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ApiKeyMetadataResponse>>> GetAll(CancellationToken cancellationToken)
    {
        var keys = await _db.ApiKeys
            .AsNoTracking()
            .OrderByDescending(apiKey => apiKey.CreatedAt)
            .Select(apiKey => new ApiKeyMetadataResponse(
                apiKey.Id,
                apiKey.Name,
                apiKey.IsActive,
                apiKey.LastUsedAt,
                apiKey.CreatedAt,
                apiKey.UpdatedAt))
            .ToListAsync(cancellationToken);

        return Ok(keys);
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Revoke(Guid id, CancellationToken cancellationToken)
    {
        var key = await _db.ApiKeys.SingleOrDefaultAsync(apiKey => apiKey.Id == id, cancellationToken);
        if (key is null)
        {
            return NotFound();
        }

        key.IsActive = false;
        await _db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }
}

public sealed record CreateApiKeyRequest(string Name);

public sealed record CreateApiKeyResponse(Guid Id, string Name, string ApiKey, string Warning);

public sealed record ApiKeyMetadataResponse(
    Guid Id,
    string Name,
    bool IsActive,
    DateTime? LastUsedAt,
    DateTime CreatedAt,
    DateTime UpdatedAt);
