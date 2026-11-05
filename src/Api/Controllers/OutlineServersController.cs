using CentralVpnController.Api.Authentication;
using CentralVpnController.Application.Outline;
using CentralVpnController.Application.Outline.Models;
using CentralVpnController.Application.Security;
using CentralVpnController.Domain;
using CentralVpnController.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CentralVpnController.Api.Controllers;

[ApiController]
[Route("api/outline-servers")]
[Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.AuthenticationScheme)]
public sealed class OutlineServersController : ControllerBase
{
    private readonly ApplicationDbContext _db;
    private readonly ISecretEncryptionService _encryption;
    private readonly IOutlineManagementClient _outlineClient;

    public OutlineServersController(
        ApplicationDbContext db,
        ISecretEncryptionService encryption,
        IOutlineManagementClient outlineClient)
    {
        _db = db;
        _encryption = encryption;
        _outlineClient = outlineClient;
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
}

public sealed record RegisterOutlineServerRequest(
    string? Name,
    string? ServerUrl,
    string? ManagementApiKey);

public sealed record UpdateOutlineCredentialRequest(string? ManagementApiKey);

public sealed record OutlineServerResponse(
    Guid Id,
    string Name,
    string ServerUrl,
    bool IsActive,
    DateTime CreatedAt,
    DateTime UpdatedAt);
