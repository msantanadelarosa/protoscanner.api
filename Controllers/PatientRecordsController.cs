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
[Route("api")]
public class PatientRecordsController(AppDbContext db, IntegrationService integration, IWebHostEnvironment environment) : ControllerBase
{
    private Guid UserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private string Actor => User.Identity?.Name ?? "Usuario";

    [HttpGet("patients/{patientId:guid}/notes")]
    public Task<List<ClinicalNote>> Notes(Guid patientId) => db.ClinicalNotes.AsNoTracking()
        .Where(x => x.PatientId == patientId).OrderByDescending(x => x.NoteDate).ToListAsync();

    [HttpPost("patients/{patientId:guid}/notes")]
    [Authorize(Roles = $"{Roles.Admin},{Roles.Doctor}")]
    public async Task<IActionResult> AddNote(Guid patientId, ClinicalNoteRequest request)
    {
        if (!await db.Patients.AnyAsync(x => x.Id == patientId)) return NotFound();
        var note = new ClinicalNote
        {
            PatientId = patientId, AuthorId = UserId, Reason = request.Reason,
            Diagnosis = request.Diagnosis, Plan = request.Plan, Content = request.Content
        };
        db.ClinicalNotes.Add(note);
        integration.Audit(UserId, Actor, "clinical_notes", note.Id, "INSERT", "Nota clínica creada.");
        await db.SaveChangesAsync();
        return Ok(note);
    }

    [HttpGet("patients/{patientId:guid}/procedures")]
    public Task<List<PatientProcedure>> Procedures(Guid patientId) => db.Procedures.AsNoTracking()
        .Where(x => x.PatientId == patientId).OrderByDescending(x => x.ProcedureDate).ToListAsync();

    [HttpPost("patients/{patientId:guid}/procedures")]
    [Authorize(Roles = $"{Roles.Admin},{Roles.Doctor}")]
    public async Task<IActionResult> AddProcedure(Guid patientId, ProcedureRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Description)) return BadRequest(new { message = "La descripción es obligatoria." });
        if (!await db.Patients.AnyAsync(x => x.Id == patientId)) return NotFound();
        var procedure = new PatientProcedure
        {
            PatientId = patientId, DoctorId = UserId, Description = request.Description.Trim(),
            Observations = request.Observations, ProcedureDate = request.ProcedureDate ?? DateTime.UtcNow
        };
        db.Procedures.Add(procedure);
        integration.Audit(UserId, Actor, "procedures", procedure.Id, "INSERT", "Procedimiento creado.");
        await db.SaveChangesAsync();
        return Ok(procedure);
    }

    [HttpGet("patients/{patientId:guid}/events")]
    public Task<List<CaseEvent>> Events(Guid patientId) => db.CaseEvents.AsNoTracking()
        .Where(x => x.PatientId == patientId).OrderByDescending(x => x.CreatedAt).ToListAsync();

    [HttpGet("patients/{patientId:guid}/documents")]
    public Task<List<PatientDocument>> Documents(Guid patientId) => db.Documents.AsNoTracking()
        .Where(x => x.PatientId == patientId).OrderByDescending(x => x.CreatedAt).ToListAsync();

    [HttpPost("patients/{patientId:guid}/documents")]
    [RequestSizeLimit(100_000_000)]
    public async Task<IActionResult> UploadDocument(Guid patientId, IFormFile file,
        [FromForm] string category = "otro", [FromForm] string? name = null, [FromForm] string? description = null)
    {
        if (!await db.Patients.AnyAsync(x => x.Id == patientId)) return NotFound();
        var path = await SaveFile(patientId, file);
        var document = new PatientDocument
        {
            PatientId = patientId, Category = category, Name = name ?? file.FileName,
            Description = description, StoragePath = path, MimeType = file.ContentType,
            SizeBytes = file.Length, UploadedBy = UserId
        };
        db.Documents.Add(document);
        integration.Audit(UserId, Actor, "documents", document.Id, "INSERT", "Documento cargado.");
        await db.SaveChangesAsync();
        return Ok(document);
    }

    [HttpGet("documents/{id:guid}/download")]
    public async Task<IActionResult> DownloadDocument(Guid id)
    {
        var document = await db.Documents.FindAsync(id);
        if (document is null) return NotFound();
        var absolute = Path.Combine(environment.ContentRootPath, document.StoragePath);
        return System.IO.File.Exists(absolute)
            ? PhysicalFile(absolute, document.MimeType ?? "application/octet-stream", document.Name)
            : NotFound();
    }

    [HttpGet("patients/{patientId:guid}/scans")]
    public Task<List<Scan3D>> Scans(Guid patientId) => db.Scans.AsNoTracking()
        .Where(x => x.PatientId == patientId).OrderByDescending(x => x.CreatedAt).ToListAsync();

    [HttpPost("patients/{patientId:guid}/scans")]
    [Authorize(Roles = $"{Roles.Admin},{Roles.Technician3D},{Roles.CadDesigner}")]
    [RequestSizeLimit(200_000_000)]
    public async Task<IActionResult> UploadScan(Guid patientId, IFormFile file, IFormFile? photo,
        [FromForm] string scanType = "munon", [FromForm] string? notes = null)
    {
        var patient = await db.Patients.Include(x => x.Site).FirstOrDefaultAsync(x => x.Id == patientId);
        if (patient is null) return NotFound();
        var scan = new Scan3D
        {
            PatientId = patientId, ScanType = scanType, FilePath = await SaveFile(patientId, file),
            PhotoPath = photo is null ? null : await SaveFile(patientId, photo),
            Notes = notes, UploadedBy = UserId
        };
        db.Scans.Add(scan);
        integration.Audit(UserId, Actor, "scans_3d", scan.Id, "INSERT", "Escaneo 3D cargado.");
        integration.Queue("scan.completed", new { entityId = scan.Id, patientId, patient.SiteId, siteCode = patient.Site?.Code, scanType, scan.CreatedAt });
        await db.SaveChangesAsync();
        return Ok(scan);
    }

    [HttpGet("scans/{id:guid}/download")]
    public async Task<IActionResult> DownloadScan(Guid id)
    {
        var scan = await db.Scans.FindAsync(id);
        if (scan is null) return NotFound();
        var absolute = Path.Combine(environment.ContentRootPath, scan.FilePath);
        return System.IO.File.Exists(absolute)
            ? PhysicalFile(absolute, "application/octet-stream", Path.GetFileName(absolute))
            : NotFound();
    }

    private async Task<string> SaveFile(Guid patientId, IFormFile file)
    {
        var directory = Path.Combine(environment.ContentRootPath, "App_Data", "uploads", patientId.ToString());
        Directory.CreateDirectory(directory);
        var fileName = $"{Guid.NewGuid():N}{Path.GetExtension(file.FileName)}";
        var absolute = Path.Combine(directory, fileName);
        await using var stream = System.IO.File.Create(absolute);
        await file.CopyToAsync(stream);
        return Path.GetRelativePath(environment.ContentRootPath, absolute);
    }
}
