using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProtoScanner.Api.Data;
using ProtoScanner.Api.Domain;
using ProtoScanner.Api.Services;

namespace ProtoScanner.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/dashboard")]
public class DashboardController(AppDbContext db, ProtoScannerSnapshotService snapshot) : ControllerBase
{
    [HttpGet("summary")]
    public async Task<IActionResult> Summary()
    {
        var today = DateTime.UtcNow.Date;
        return Ok(new
        {
            patients = await db.Patients.CountAsync(),
            activeCases = await db.Patients.CountAsync(x => x.CaseStatus != CaseStatus.Cerrado && x.CaseStatus != CaseStatus.Rechazado),
            appointmentsToday = await db.Appointments.CountAsync(x => x.ScheduledAt >= today && x.ScheduledAt < today.AddDays(1)),
            completedAppointments = await db.Appointments.CountAsync(x => x.Status == AppointmentStatus.Completada),
            scans = await db.Scans.CountAsync(),
            delivered = await db.Patients.CountAsync(x => x.CaseStatus == CaseStatus.Entregado || x.CaseStatus == CaseStatus.Seguimiento || x.CaseStatus == CaseStatus.Cerrado),
            notes = await db.ClinicalNotes.CountAsync(),
            procedures = await db.Procedures.CountAsync(),
            documents = await db.Documents.CountAsync(),
            byStatus = await db.Patients.GroupBy(x => x.CaseStatus)
                .Select(x => new { status = x.Key, count = x.Count() })
                .OrderByDescending(x => x.count)
                .ToListAsync()
        });
    }

    [HttpPost("publish-snapshot")]
    public async Task<IActionResult> PublishSnapshot()
    {
        await snapshot.QueueDashboardSnapshotAsync();
        await db.SaveChangesAsync();
        return Accepted();
    }
}
