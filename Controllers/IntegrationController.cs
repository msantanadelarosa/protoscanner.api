using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProtoScanner.Api.Data;
using ProtoScanner.Api.Domain;
using ProtoScanner.Api.Services;

namespace ProtoScanner.Api.Controllers;

[ApiController]
[Authorize(Roles = Roles.Admin)]
[Route("api/integration")]
public class IntegrationController(AppDbContext db, ProtoScannerSnapshotService snapshot) : ControllerBase
{
    [HttpGet("outbox")]
    public async Task<IActionResult> Outbox([FromQuery] int take = 50)
    {
        var rows = await db.IntegrationOutbox.AsNoTracking()
            .OrderByDescending(x => x.OccurredAt)
            .Take(Math.Clamp(take, 1, 200))
            .Select(x => new
            {
                x.Id,
                x.EventId,
                x.EventType,
                x.OccurredAt,
                x.ProcessedAt,
                x.Attempts,
                x.NextAttemptAt,
                x.LastError
            })
            .ToListAsync();

        return Ok(rows);
    }

    [HttpPost("publish-snapshot")]
    public async Task<IActionResult> PublishSnapshot()
    {
        await snapshot.QueueDashboardSnapshotAsync();
        await db.SaveChangesAsync();
        return Accepted(new { message = "Snapshot encolado para ITLA Insight Hub." });
    }
}
