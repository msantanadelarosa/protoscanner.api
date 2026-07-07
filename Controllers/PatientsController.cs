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
[Authorize(Roles = $"{Roles.Admin},{Roles.Doctor},{Roles.Assistant},{Roles.Technician3D},{Roles.CadDesigner}")]
[Route("api/patients")]
public class PatientsController(AppDbContext db, IntegrationService integration) : ControllerBase
{
    private Guid UserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private string Actor => User.Identity?.Name ?? "Usuario";

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? search, [FromQuery] Guid? siteId, [FromQuery] CaseStatus? status)
    {
        var query = db.Patients.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var value = search.Trim();
            query = query.Where(x => x.FirstName.Contains(value) || x.LastName.Contains(value) ||
                (x.DocumentId != null && x.DocumentId.Contains(value)) || (x.Phone != null && x.Phone.Contains(value)));
        }
        if (siteId.HasValue) query = query.Where(x => x.SiteId == siteId);
        if (status.HasValue) query = query.Where(x => x.CaseStatus == status);
        return Ok((await query.OrderByDescending(x => x.CreatedAt).Take(500).ToListAsync()).Select(Map));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id)
    {
        var patient = await db.Patients.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        return patient is null ? NotFound() : Ok(Map(patient));
    }

    [HttpPost]
    [Authorize(Roles = $"{Roles.Admin},{Roles.Doctor},{Roles.Assistant}")]
    public async Task<IActionResult> Create(SavePatientRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.FirstName) || string.IsNullOrWhiteSpace(request.LastName))
            return BadRequest(new { message = "Nombre y apellido son obligatorios." });
        var patient = new Patient { CreatedById = UserId };
        Apply(patient, request);
        db.Patients.Add(patient);
        var siteCode = request.SiteId.HasValue ? await db.Sites.Where(x => x.Id == request.SiteId).Select(x => x.Code).FirstOrDefaultAsync() : null;
        integration.Audit(UserId, Actor, "patients", patient.Id, "INSERT", "Paciente creado.");
        integration.Queue("patient.created", new { entityId = patient.Id, patient.SiteId, siteCode, patient.CaseStatus, patient.AptStatus, patient.CreatedAt });
        await db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = patient.Id }, Map(patient));
    }

    [HttpPut("{id:guid}")]
    [Authorize(Roles = $"{Roles.Admin},{Roles.Doctor},{Roles.Assistant}")]
    public async Task<IActionResult> Update(Guid id, SavePatientRequest request)
    {
        var patient = await db.Patients.FindAsync(id);
        if (patient is null) return NotFound();
        var previous = patient.CaseStatus;
        Apply(patient, request);
        patient.UpdatedAt = DateTime.UtcNow;
        integration.Audit(UserId, Actor, "patients", patient.Id, "UPDATE", "Paciente actualizado.");
        if (previous != patient.CaseStatus)
            await QueueStatus(patient, previous);
        await db.SaveChangesAsync();
        return Ok(Map(patient));
    }

    [HttpPatch("{id:guid}/status")]
    public async Task<IActionResult> Status(Guid id, CaseStatusRequest request)
    {
        var patient = await db.Patients.FindAsync(id);
        if (patient is null) return NotFound();
        var previous = patient.CaseStatus;
        if (previous == request.Status) return NoContent();
        patient.CaseStatus = request.Status;
        patient.UpdatedAt = DateTime.UtcNow;
        db.CaseEvents.Add(new CaseEvent
        {
            PatientId = id,
            ActorId = UserId,
            EventType = "status.changed",
            Description = $"Estado cambiado de {previous} a {request.Status}."
        });
        integration.Audit(UserId, Actor, "patients", id, "STATUS", $"Estado cambiado a {request.Status}.");
        await QueueStatus(patient, previous);
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Roles = Roles.Admin)]
    public async Task<IActionResult> Delete(Guid id)
    {
        var patient = await db.Patients.FindAsync(id);
        if (patient is null) return NotFound();
        db.Patients.Remove(patient);
        integration.Audit(UserId, Actor, "patients", id, "DELETE", "Paciente eliminado.");
        await db.SaveChangesAsync();
        return NoContent();
    }

    private async Task QueueStatus(Patient patient, CaseStatus previous)
    {
        var siteCode = patient.SiteId.HasValue
            ? await db.Sites.Where(x => x.Id == patient.SiteId).Select(x => x.Code).FirstOrDefaultAsync()
            : null;
        integration.Queue("case.status.changed", new
        {
            entityId = patient.Id,
            patient.SiteId,
            siteCode,
            previousStatus = previous,
            currentStatus = patient.CaseStatus
        });
    }

    private static void Apply(Patient patient, SavePatientRequest request)
    {
        patient.FirstName = request.FirstName.Trim();
        patient.LastName = request.LastName.Trim();
        patient.DocumentId = request.DocumentId;
        patient.BirthDate = request.BirthDate;
        patient.Sex = request.Sex;
        patient.Phone = request.Phone;
        patient.Email = request.Email;
        patient.Address = request.Address;
        patient.BloodType = request.BloodType;
        patient.Allergies = request.Allergies;
        patient.MedicalHistory = request.MedicalHistory;
        patient.CurrentMedication = request.CurrentMedication;
        patient.EmergencyContactName = request.EmergencyContactName;
        patient.EmergencyContactPhone = request.EmergencyContactPhone;
        patient.Notes = request.Notes;
        patient.AmputationSide = request.AmputationSide;
        patient.AmputationType = request.AmputationType;
        patient.AmputationDate = request.AmputationDate;
        patient.AmputationCause = request.AmputationCause;
        patient.InsuranceProvider = request.InsuranceProvider;
        patient.InsuranceNumber = request.InsuranceNumber;
        patient.GuardianName = request.GuardianName;
        patient.GuardianPhone = request.GuardianPhone;
        patient.SiteId = request.SiteId;
        if (request.CaseStatus.HasValue) patient.CaseStatus = request.CaseStatus.Value;
        if (request.AptStatus.HasValue) patient.AptStatus = request.AptStatus.Value;
    }

    private static PatientResponse Map(Patient x) => new(
        x.Id, x.FirstName, x.LastName, x.DocumentId, x.BirthDate, x.Sex, x.Phone, x.Email, x.Address,
        x.BloodType, x.Allergies, x.MedicalHistory, x.CurrentMedication, x.EmergencyContactName,
        x.EmergencyContactPhone, x.Notes, x.AmputationSide, x.AmputationType, x.AmputationDate,
        x.AmputationCause, x.InsuranceProvider, x.InsuranceNumber, x.GuardianName, x.GuardianPhone,
        x.CaseStatus, x.AptStatus, x.SiteId, x.CreatedAt, x.UpdatedAt);
}
