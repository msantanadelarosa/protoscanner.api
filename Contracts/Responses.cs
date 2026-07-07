using ProtoScanner.Api.Domain;

namespace ProtoScanner.Api.Contracts;

public record UserResponse(Guid Id, string Email, string FullName);
public record AuthResponse(string AccessToken, string RefreshToken, DateTime ExpiresAt, UserResponse User, string[] Roles);

public record PatientResponse(
    Guid Id,
    string FirstName,
    string LastName,
    string? DocumentId,
    DateOnly? BirthDate,
    string? Sex,
    string? Phone,
    string? Email,
    string? Address,
    string? BloodType,
    string? Allergies,
    string? MedicalHistory,
    string? CurrentMedication,
    string? EmergencyContactName,
    string? EmergencyContactPhone,
    string? Notes,
    AmputationSide? AmputationSide,
    AmputationType? AmputationType,
    DateOnly? AmputationDate,
    string? AmputationCause,
    string? InsuranceProvider,
    string? InsuranceNumber,
    string? GuardianName,
    string? GuardianPhone,
    CaseStatus CaseStatus,
    AptStatus AptStatus,
    Guid? SiteId,
    DateTime CreatedAt,
    DateTime UpdatedAt);

public record WarehouseResponse(Guid Id, string Code, string Name, bool IsActive);
public record InventoryItemResponse(Guid Id, string Code, string Description, string Unit, int MinimumStock, bool IsActive, DateTime CreatedAt);
public record InventoryLotResponse(Guid Id, Guid InventoryItemId, string ItemCode, string ItemDescription, Guid WarehouseId, string WarehouseCode, string LotNumber, int QuantityInitial, int QuantityAvailable, int QuantityReserved, DateTime ReceivedAt, DateOnly? ExpiresAt, string? Notes);
public record InventorySummaryResponse(Guid ItemId, string Code, string Description, string Unit, int MinimumStock, int QuantityAvailable, int QuantityReserved, int QuantityTotal, bool IsLowStock, List<InventoryWarehouseStockResponse> Warehouses);
public record InventoryWarehouseStockResponse(Guid WarehouseId, string WarehouseCode, string WarehouseName, int QuantityAvailable, int QuantityReserved);
public record InventoryMovementResponse(Guid Id, InventoryMovementType Type, Guid ItemId, string ItemCode, string ItemDescription, Guid WarehouseId, string WarehouseCode, Guid? PatientId, Guid? BatchId, Guid? ProcedureId, int Quantity, string Notes, DateTime CreatedAt);
public record PatientPartBatchItemResponse(Guid Id, Guid ItemId, string ItemCode, string ItemDescription, Guid LotId, string LotNumber, int Quantity);
public record PatientPartBatchResponse(Guid Id, Guid PatientId, Guid WarehouseId, string WarehouseCode, string WarehouseName, PatientPartBatchStatus Status, string? Notes, DateTime CreatedAt, DateTime? ConfirmedAt, DateTime? ClosedAt, List<PatientPartBatchItemResponse> Items);
