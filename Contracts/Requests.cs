using System.ComponentModel.DataAnnotations;
using ProtoScanner.Api.Domain;

namespace ProtoScanner.Api.Contracts;

public record RegisterRequest([EmailAddress] string Email, [MinLength(6)] string Password, string FullName);
public record LoginRequest([EmailAddress] string Email, string Password);
public record RefreshRequest(string RefreshToken);
public record RoleRequest(string Role, bool Enabled);
public record SiteRequest(string Code, string Name, string? Address, string? Phone);
public record SiteStatusRequest(bool Active);

public record SavePatientRequest(
    string FirstName,
    string LastName,
    string? DocumentId = null,
    DateOnly? BirthDate = null,
    string? Sex = null,
    string? Phone = null,
    string? Email = null,
    string? Address = null,
    string? BloodType = null,
    string? Allergies = null,
    string? MedicalHistory = null,
    string? CurrentMedication = null,
    string? EmergencyContactName = null,
    string? EmergencyContactPhone = null,
    string? Notes = null,
    AmputationSide? AmputationSide = null,
    AmputationType? AmputationType = null,
    DateOnly? AmputationDate = null,
    string? AmputationCause = null,
    string? InsuranceProvider = null,
    string? InsuranceNumber = null,
    string? GuardianName = null,
    string? GuardianPhone = null,
    CaseStatus? CaseStatus = null,
    AptStatus? AptStatus = null,
    Guid? SiteId = null);

public record CaseStatusRequest(CaseStatus Status);
public record ClinicalNoteRequest(string? Reason, string? Diagnosis, string? Plan, string? Content);
public record ProcedureRequest(string Description, string? Observations, DateTime? ProcedureDate = null);
public record AppointmentRequest(Guid PatientId, Guid ProviderId, Guid SiteId, AppointmentType AppointmentType, DateTime ScheduledAt, short DurationMinutes = 30, string? Notes = null);
public record AppointmentStatusRequest(AppointmentStatus Status);

public record InventoryItemRequest(string Code, string Description, string Unit = "pieza", int MinimumStock = 0, bool IsActive = true);
public record InventoryReceiptRequest(Guid ItemId, Guid WarehouseId, int Quantity, string? LotNumber = null, DateTime? ReceivedAt = null, DateOnly? ExpiresAt = null, string? Notes = null);
public record InventoryIssueRequest(Guid ItemId, Guid WarehouseId, int Quantity, Guid? PatientId = null, Guid? ProcedureId = null, string? Notes = null);
public record InventoryTransferRequest(Guid ItemId, Guid SourceWarehouseId, Guid DestinationWarehouseId, int Quantity, string? Notes = null);
public record InventoryAdjustmentRequest(Guid ItemId, Guid WarehouseId, int QuantityDelta, string Notes);
public record PatientPartBatchLineRequest(Guid ItemId, int Quantity);
public record PatientPartBatchRequest(Guid WarehouseId, List<PatientPartBatchLineRequest> Items, string? Notes = null);
public record PatientPartBatchConfirmRequest(Guid? ProcedureId = null, string? Notes = null);
