using CentralVpnController.Api.Authentication;
using CentralVpnController.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CentralVpnController.Api.Controllers;

[ApiController]
[Route("api/operations")]
[Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.AuthenticationScheme)]
public sealed class OperationsController(ApplicationDbContext db) : ControllerBase
{
    [HttpGet("logs")]
    public async Task<ActionResult<IReadOnlyList<EventLogResponse>>> Logs(
        CancellationToken cancellationToken)
    {
        var logs = await db.CentralEventLogs.AsNoTracking()
            .OrderByDescending(x => x.CreatedAt)
            .Take(200)
            .Select(x => new EventLogResponse(
                x.Id, x.Level, x.EventType, x.Message,
                x.OutlineServerId, x.OutlineAccessKeyId, x.CreatedAt))
            .ToListAsync(cancellationToken);
        return Ok(logs);
    }

    [HttpGet("archives")]
    public async Task<ActionResult<IReadOnlyList<ArchiveResponse>>> Archives(
        CancellationToken cancellationToken)
    {
        var archives = await db.AccessKeyArchives.AsNoTracking()
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => new ArchiveResponse(
                x.Id, x.OutlineServerId, x.OutlineAccessKeyId,
                x.KeyName, x.Reason, x.CreatedAt))
            .ToListAsync(cancellationToken);
        return Ok(archives);
    }

    [HttpGet("archives/{id:guid}/download")]
    public async Task<IActionResult> Download(
        Guid id,
        CancellationToken cancellationToken)
    {
        var archive = await db.AccessKeyArchives.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (archive is null) return NotFound();
        return File(
            System.Text.Encoding.UTF8.GetBytes(archive.JsonPayload),
            "application/json",
            $"access-key-{archive.OutlineAccessKeyId}-{archive.Id}.json");
    }

    [HttpGet("archives/{id:guid}/view")]
    public async Task<IActionResult> View(
        Guid id,
        CancellationToken cancellationToken)
    {
        var archive = await db.AccessKeyArchives.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        return archive is null
            ? NotFound()
            : Content(archive.JsonPayload, "application/json");
    }
}

public sealed record EventLogResponse(
    Guid Id, string Level, string EventType, string Message,
    Guid? OutlineServerId, Guid? OutlineAccessKeyId, DateTime CreatedAt);

public sealed record ArchiveResponse(
    Guid Id, Guid OutlineServerId, string OutlineAccessKeyId,
    string KeyName, string Reason, DateTime CreatedAt);
