using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProtoScanner.Api.Contracts;
using ProtoScanner.Api.Data;
using ProtoScanner.Api.Domain;
using ProtoScanner.Api.Services;

namespace ProtoScanner.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/appointments")]
public class AppointmentsController(AppDbContext db, IntegrationService integration) : ControllerBase
{
    private Guid UserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] Guid? siteId, [FromQuery] AppointmentStatus? status)
    {
        var query = db.Appointments.AsNoTracking().Include(x => x.Patient).Include(x => x.Site).AsQueryable();
        if (siteId.HasValue) query = query.Where(x => x.SiteId == siteId);
        if (status.HasValue) query = query.Where(x => x.Status == status);
        return Ok(await query.OrderBy(x => x.ScheduledAt).Take(500).Select(x => new
        {
            x.Id, x.PatientId, x.ProviderId, x.SiteId, x.AppointmentType, x.ScheduledAt,
            x.DurationMinutes, x.Status, x.Notes, x.CompletedAt,
            Patient = new { x.Patient.Id, x.Patient.FirstName, x.Patient.LastName },
            Site = new { x.Site.Id, x.Site.Name }
        }).ToListAsync());
    }

    [HttpPost]
    public async Task<IActionResult> Create(AppointmentRequest request)
    {
        var end = request.ScheduledAt.AddMinutes(request.DurationMinutes);
        var overlap = await db.Appointments.AnyAsync(x =>
            x.ProviderId == request.ProviderId &&
            x.Status != AppointmentStatus.Cancelada &&
            x.Status != AppointmentStatus.NoShow &&
            x.ScheduledAt < end &&
            x.ScheduledAt.AddMinutes(x.DurationMinutes) > request.ScheduledAt);
        if (overlap) return Conflict(new { message = "El proveedor ya tiene una cita en ese horario." });

        var siteCode = await db.Sites.Where(x => x.Id == request.SiteId).Select(x => x.Code).FirstOrDefaultAsync();
        var appointment = new Appointment
        {
            PatientId = request.PatientId, ProviderId = request.ProviderId, SiteId = request.SiteId,
            AppointmentType = request.AppointmentType, ScheduledAt = request.ScheduledAt,
            DurationMinutes = request.DurationMinutes, Notes = request.Notes, CreatedBy = UserId
        };
        db.Appointments.Add(appointment);
        integration.Queue("appointment.created", new
        {
            entityId = appointment.Id, appointment.PatientId, appointment.SiteId, siteCode,
            appointment.AppointmentType, appointment.ScheduledAt
        });
        await db.SaveChangesAsync();
        return Ok(appointment);
    }

    [HttpPatch("{id:guid}/status")]
    public async Task<IActionResult> Status(Guid id, AppointmentStatusRequest request)
    {
        var appointment = await db.Appointments.Include(x => x.Patient).Include(x => x.Site).FirstOrDefaultAsync(x => x.Id == id);
        if (appointment is null) return NotFound();
        appointment.Status = request.Status;
        appointment.UpdatedAt = DateTime.UtcNow;

        if (request.Status == AppointmentStatus.Completada)
        {
            appointment.CompletedAt = DateTime.UtcNow;
            appointment.Patient.CaseStatus = NextStatus(appointment.AppointmentType, appointment.Patient.CaseStatus);
            db.CaseEvents.Add(new CaseEvent
            {
                PatientId = appointment.PatientId, ActorId = UserId,
                EventType = "appointment.completed", Description = $"Cita {appointment.AppointmentType} completada."
            });
            integration.Queue("appointment.completed", new
            {
                entityId = appointment.Id, appointment.PatientId, appointment.SiteId,
                siteCode = appointment.Site.Code, appointment.AppointmentType, appointment.CompletedAt,
                currentStatus = appointment.Patient.CaseStatus
            });
            if (appointment.AppointmentType == AppointmentType.Entrega)
                integration.Queue("prosthesis.delivered", new
                {
                    entityId = appointment.Id, appointment.PatientId, appointment.SiteId,
                    siteCode = appointment.Site.Code, deliveredAt = appointment.CompletedAt
                });
        }
        else if (request.Status == AppointmentStatus.Cancelada)
        {
            integration.Queue("appointment.cancelled", new
            {
                entityId = appointment.Id, appointment.PatientId, appointment.SiteId,
                siteCode = appointment.Site.Code, appointment.AppointmentType
            });
        }
        await db.SaveChangesAsync();
        return NoContent();
    }

    private static CaseStatus NextStatus(AppointmentType type, CaseStatus current) => type switch
    {
        AppointmentType.Consulta1 => CaseStatus.EvaluadoConsulta1,
        AppointmentType.Escaneo => CaseStatus.Escaneado,
        AppointmentType.PruebaSocket => CaseStatus.SocketAprobado,
        AppointmentType.Entrega => CaseStatus.Entregado,
        _ => current
    };
}
