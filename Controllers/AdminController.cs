using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProtoScanner.Api.Contracts;
using ProtoScanner.Api.Data;
using ProtoScanner.Api.Domain;

namespace ProtoScanner.Api.Controllers;

[ApiController]
[Authorize]
[Route("api")]
public class AdminController(AppDbContext db) : ControllerBase
{
    [HttpGet("sites")]
    public Task<List<Site>> Sites() => db.Sites.AsNoTracking().OrderBy(x => x.Name).ToListAsync();

    [HttpPost("sites")]
    [Authorize(Roles = Roles.Admin)]
    public async Task<IActionResult> CreateSite(SiteRequest request)
    {
        if (await db.Sites.AnyAsync(x => x.Code == request.Code.Trim())) return Conflict(new { message = "El código ya existe." });
        var site = new Site { Code = request.Code.Trim(), Name = request.Name.Trim(), Address = request.Address, Phone = request.Phone };
        db.Sites.Add(site);
        await db.SaveChangesAsync();
        return Ok(site);
    }

    [HttpPatch("sites/{id:guid}/status")]
    [Authorize(Roles = Roles.Admin)]
    public async Task<IActionResult> SiteStatus(Guid id, SiteStatusRequest request)
    {
        var site = await db.Sites.FindAsync(id);
        if (site is null) return NotFound();
        site.Active = request.Active;
        site.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpGet("admin/users")]
    [Authorize(Roles = Roles.Admin)]
    public async Task<IActionResult> Users() => Ok(await db.Users.AsNoTracking().Include(x => x.Roles)
        .OrderBy(x => x.FullName)
        .Select(x => new { x.Id, x.FullName, x.Email, x.IsActive, x.CreatedAt, Roles = x.Roles.Select(r => r.Role).ToArray() })
        .ToListAsync());

    [HttpPatch("admin/users/{id:guid}/role")]
    [Authorize(Roles = Roles.Admin)]
    public async Task<IActionResult> Role(Guid id, RoleRequest request)
    {
        if (!Roles.All.Contains(request.Role)) return BadRequest(new { message = "Rol inválido." });
        var user = await db.Users.Include(x => x.Roles).FirstOrDefaultAsync(x => x.Id == id);
        if (user is null) return NotFound();
        var role = user.Roles.FirstOrDefault(x => x.Role == request.Role);
        if (request.Enabled && role is null) user.Roles.Add(new UserRole { Role = request.Role });
        if (!request.Enabled && role is not null) db.UserRoles.Remove(role);
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpGet("providers")]
    public async Task<IActionResult> Providers() => Ok(await db.Users.AsNoTracking().Include(x => x.Roles)
        .Where(x => x.IsActive && x.Roles.Any(r => r.Role == Roles.Doctor || r.Role == Roles.Technician3D))
        .Select(x => new { x.Id, x.FullName, x.Email, Roles = x.Roles.Select(r => r.Role).ToArray() })
        .ToListAsync());

    [HttpGet("audit")]
    [Authorize(Roles = Roles.Admin)]
    public async Task<IActionResult> Audit([FromQuery] int take = 200) =>
        Ok(await db.AuditLogs.AsNoTracking().OrderByDescending(x => x.CreatedAt)
            .Take(Math.Clamp(take, 1, 1000)).ToListAsync());
}
