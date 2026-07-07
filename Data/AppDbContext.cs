using Microsoft.EntityFrameworkCore;
using ProtoScanner.Api.Domain;

namespace ProtoScanner.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<Site> Sites => Set<Site>();
    public DbSet<Patient> Patients => Set<Patient>();
    public DbSet<ClinicalNote> ClinicalNotes => Set<ClinicalNote>();
    public DbSet<PatientProcedure> Procedures => Set<PatientProcedure>();
    public DbSet<PatientDocument> Documents => Set<PatientDocument>();
    public DbSet<Scan3D> Scans => Set<Scan3D>();
    public DbSet<CaseEvent> CaseEvents => Set<CaseEvent>();
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<IntegrationOutbox> IntegrationOutbox => Set<IntegrationOutbox>();
    public DbSet<InventoryItem> InventoryItems => Set<InventoryItem>();
    public DbSet<Warehouse> Warehouses => Set<Warehouse>();
    public DbSet<InventoryLot> InventoryLots => Set<InventoryLot>();
    public DbSet<InventoryMovement> InventoryMovements => Set<InventoryMovement>();
    public DbSet<PatientPartBatch> PatientPartBatches => Set<PatientPartBatch>();
    public DbSet<PatientPartBatchItem> PatientPartBatchItems => Set<PatientPartBatchItem>();
    public DbSet<ProcedureInventoryConsumption> ProcedureInventoryConsumptions => Set<ProcedureInventoryConsumption>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<AppUser>(e =>
        {
            e.ToTable("users");
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.Email).HasMaxLength(320);
        });
        model.Entity<UserRole>(e =>
        {
            e.ToTable("user_roles");
            e.HasKey(x => new { x.UserId, x.Role });
            e.Property(x => x.Role).HasMaxLength(40);
            e.HasOne(x => x.User).WithMany(x => x.Roles).HasForeignKey(x => x.UserId);
        });
        model.Entity<RefreshToken>(e =>
        {
            e.ToTable("refresh_tokens");
            e.HasIndex(x => x.TokenHash).IsUnique();
        });
        model.Entity<Site>(e =>
        {
            e.ToTable("sites");
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Code).HasMaxLength(80);
        });
        model.Entity<Patient>(e =>
        {
            e.ToTable("patients");
            e.HasIndex(x => x.DocumentId).IsUnique().HasFilter("[DocumentId] IS NOT NULL");
            e.Property(x => x.CaseStatus).HasConversion<string>().HasMaxLength(40);
            e.Property(x => x.AptStatus).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.AmputationSide).HasConversion<string>().HasMaxLength(24);
            e.Property(x => x.AmputationType).HasConversion<string>().HasMaxLength(32);
            e.HasOne(x => x.Site).WithMany().HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.SetNull);
        });
        model.Entity<ClinicalNote>().ToTable("clinical_notes");
        model.Entity<PatientProcedure>().ToTable("procedures");
        model.Entity<PatientDocument>().ToTable("documents");
        model.Entity<Scan3D>().ToTable("scans_3d");
        model.Entity<CaseEvent>().ToTable("case_events");
        model.Entity<AuditLog>().ToTable("audit_log");
        model.Entity<Appointment>(e =>
        {
            e.ToTable("appointments");
            e.Property(x => x.AppointmentType).HasConversion<string>().HasMaxLength(40);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            e.HasIndex(x => new { x.ProviderId, x.ScheduledAt });
            e.HasIndex(x => new { x.SiteId, x.ScheduledAt });
        });
        model.Entity<IntegrationOutbox>(e =>
        {
            e.ToTable("integration_outbox");
            e.HasIndex(x => x.EventId).IsUnique();
            e.HasIndex(x => new { x.ProcessedAt, x.NextAttemptAt });
        });
        model.Entity<InventoryItem>(e =>
        {
            e.ToTable("inventory_items");
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Code).HasMaxLength(80);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.Unit).HasMaxLength(40);
        });
        model.Entity<Warehouse>(e =>
        {
            e.ToTable("warehouses");
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(160);
        });
        model.Entity<InventoryLot>(e =>
        {
            e.ToTable("inventory_lots");
            e.HasIndex(x => new { x.InventoryItemId, x.WarehouseId, x.ReceivedAt });
            e.Property(x => x.LotNumber).HasMaxLength(100);
            e.HasOne(x => x.InventoryItem).WithMany().HasForeignKey(x => x.InventoryItemId);
            e.HasOne(x => x.Warehouse).WithMany().HasForeignKey(x => x.WarehouseId);
        });
        model.Entity<InventoryMovement>(e =>
        {
            e.ToTable("inventory_movements");
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(40);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.HasIndex(x => new { x.InventoryItemId, x.WarehouseId, x.CreatedAt });
            e.HasIndex(x => x.PatientId);
            e.HasOne(x => x.InventoryItem).WithMany().HasForeignKey(x => x.InventoryItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Warehouse).WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.InventoryLot).WithMany().HasForeignKey(x => x.InventoryLotId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Patient).WithMany().HasForeignKey(x => x.PatientId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.PatientPartBatch).WithMany().HasForeignKey(x => x.PatientPartBatchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Procedure).WithMany().HasForeignKey(x => x.ProcedureId).OnDelete(DeleteBehavior.SetNull);
        });
        model.Entity<PatientPartBatch>(e =>
        {
            e.ToTable("patient_part_batches");
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(40);
            e.HasIndex(x => new { x.PatientId, x.CreatedAt });
            e.HasOne(x => x.Patient).WithMany().HasForeignKey(x => x.PatientId);
            e.HasOne(x => x.Warehouse).WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Procedure).WithMany().HasForeignKey(x => x.ProcedureId).OnDelete(DeleteBehavior.SetNull);
        });
        model.Entity<PatientPartBatchItem>(e =>
        {
            e.ToTable("patient_part_batch_items");
            e.HasOne(x => x.PatientPartBatch).WithMany(x => x.Items).HasForeignKey(x => x.PatientPartBatchId);
            e.HasOne(x => x.InventoryItem).WithMany().HasForeignKey(x => x.InventoryItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.InventoryLot).WithMany().HasForeignKey(x => x.InventoryLotId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<ProcedureInventoryConsumption>(e =>
        {
            e.ToTable("procedure_inventory_consumptions");
            e.HasOne(x => x.Procedure).WithMany().HasForeignKey(x => x.ProcedureId);
            e.HasOne(x => x.InventoryItem).WithMany().HasForeignKey(x => x.InventoryItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.InventoryLot).WithMany().HasForeignKey(x => x.InventoryLotId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Warehouse).WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
