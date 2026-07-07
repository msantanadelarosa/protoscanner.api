using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ProtoScanner.Api.Data;
using ProtoScanner.Api.Domain;

namespace ProtoScanner.Api.Services;

public static class DatabaseInitializer
{
    public static async Task InitializeAsync(IServiceProvider services, IConfiguration configuration)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<AppUser>>();
        await db.Database.EnsureCreatedAsync();
        await EnsureAuthSchemaAsync(db);
        await CreateInventorySchemaAsync(db);

        var email = configuration["Seed:AdminEmail"]?.Trim().ToLowerInvariant();
        var password = configuration["Seed:AdminPassword"];
        if (!string.IsNullOrWhiteSpace(email) && !string.IsNullOrWhiteSpace(password))
        {
            var admin = await db.Users.Include(x => x.Roles).FirstOrDefaultAsync(x => x.Email == email);
            if (admin is null)
            {
                admin = new AppUser
                {
                    Email = email,
                    FullName = configuration["Seed:AdminFullName"] ?? "Administrador ProtoScanner"
                };
                db.Users.Add(admin);
            }
            admin.IsActive = true;
            admin.PasswordHash = hasher.HashPassword(admin, password);
            if (!admin.Roles.Any(x => x.Role == Roles.Admin)) admin.Roles.Add(new UserRole { Role = Roles.Admin });
            if (!admin.Roles.Any(x => x.Role == Roles.Doctor)) admin.Roles.Add(new UserRole { Role = Roles.Doctor });
            if (!admin.Roles.Any(x => x.Role == Roles.Inventory)) admin.Roles.Add(new UserRole { Role = Roles.Inventory });
        }

        if (!await db.Sites.AnyAsync())
        {
            db.Sites.AddRange(
                new Site { Code = "caleta", Name = "La Caleta", Address = "La Caleta, Boca Chica" },
                new Site { Code = "parque_este", Name = "Parque del Este", Address = "Santo Domingo Este" },
                new Site { Code = "hospital_militar", Name = "Hospital Militar Ramon de Lara", Address = "Base Aerea San Isidro" });
        }

        await SeedInventoryAsync(db);
        await db.SaveChangesAsync();
    }

    private static async Task EnsureAuthSchemaAsync(AppDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync("""
IF OBJECT_ID(N'[users]', N'U') IS NULL
BEGIN
    CREATE TABLE [users] (
        [Id] uniqueidentifier NOT NULL,
        [Email] nvarchar(320) NOT NULL,
        [FullName] nvarchar(max) NOT NULL,
        [PasswordHash] nvarchar(max) NOT NULL,
        [IsActive] bit NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        [LastSignInAt] datetime2 NULL,
        CONSTRAINT [PK_users] PRIMARY KEY ([Id])
    );
    CREATE UNIQUE INDEX [IX_users_Email] ON [users] ([Email]);
END
IF COL_LENGTH('users', 'FullName') IS NULL
    ALTER TABLE [users] ADD [FullName] nvarchar(max) NOT NULL CONSTRAINT [DF_users_FullName] DEFAULT '';
IF COL_LENGTH('users', 'PasswordHash') IS NULL
    ALTER TABLE [users] ADD [PasswordHash] nvarchar(max) NOT NULL CONSTRAINT [DF_users_PasswordHash] DEFAULT '';
IF COL_LENGTH('users', 'IsActive') IS NULL
    ALTER TABLE [users] ADD [IsActive] bit NOT NULL CONSTRAINT [DF_users_IsActive] DEFAULT 1;
IF COL_LENGTH('users', 'CreatedAt') IS NULL
    ALTER TABLE [users] ADD [CreatedAt] datetime2 NOT NULL CONSTRAINT [DF_users_CreatedAt] DEFAULT SYSUTCDATETIME();
IF COL_LENGTH('users', 'LastSignInAt') IS NULL
    ALTER TABLE [users] ADD [LastSignInAt] datetime2 NULL;

IF OBJECT_ID(N'[user_roles]', N'U') IS NULL
BEGIN
    CREATE TABLE [user_roles] (
        [UserId] uniqueidentifier NOT NULL,
        [Role] nvarchar(40) NOT NULL,
        CONSTRAINT [PK_user_roles] PRIMARY KEY ([UserId], [Role])
    );
END

IF OBJECT_ID(N'[refresh_tokens]', N'U') IS NULL
BEGIN
    CREATE TABLE [refresh_tokens] (
        [Id] uniqueidentifier NOT NULL,
        [UserId] uniqueidentifier NOT NULL,
        [TokenHash] nvarchar(450) NOT NULL,
        [ExpiresAt] datetime2 NOT NULL,
        [RevokedAt] datetime2 NULL,
        [ReplacedByTokenHash] nvarchar(max) NULL,
        CONSTRAINT [PK_refresh_tokens] PRIMARY KEY ([Id])
    );
    CREATE UNIQUE INDEX [IX_refresh_tokens_TokenHash] ON [refresh_tokens] ([TokenHash]);
END
IF COL_LENGTH('refresh_tokens', 'UserId') IS NULL
    ALTER TABLE [refresh_tokens] ADD [UserId] uniqueidentifier NOT NULL CONSTRAINT [DF_refresh_tokens_UserId] DEFAULT '00000000-0000-0000-0000-000000000000';
IF COL_LENGTH('refresh_tokens', 'TokenHash') IS NULL
    ALTER TABLE [refresh_tokens] ADD [TokenHash] nvarchar(450) NOT NULL CONSTRAINT [DF_refresh_tokens_TokenHash] DEFAULT '';
IF COL_LENGTH('refresh_tokens', 'ExpiresAt') IS NULL
    ALTER TABLE [refresh_tokens] ADD [ExpiresAt] datetime2 NOT NULL CONSTRAINT [DF_refresh_tokens_ExpiresAt] DEFAULT SYSUTCDATETIME();
IF COL_LENGTH('refresh_tokens', 'RevokedAt') IS NULL
    ALTER TABLE [refresh_tokens] ADD [RevokedAt] datetime2 NULL;
IF COL_LENGTH('refresh_tokens', 'ReplacedByTokenHash') IS NULL
    ALTER TABLE [refresh_tokens] ADD [ReplacedByTokenHash] nvarchar(max) NULL;
""");
    }

    private static async Task CreateInventorySchemaAsync(AppDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync("""
IF OBJECT_ID(N'[inventory_items]', N'U') IS NULL
BEGIN
    CREATE TABLE [inventory_items] (
        [Id] uniqueidentifier NOT NULL,
        [Code] nvarchar(80) NOT NULL,
        [Description] nvarchar(500) NOT NULL,
        [Unit] nvarchar(40) NOT NULL,
        [MinimumStock] int NOT NULL,
        [IsActive] bit NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        [UpdatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_inventory_items] PRIMARY KEY ([Id])
    );
    CREATE UNIQUE INDEX [IX_inventory_items_Code] ON [inventory_items] ([Code]);
END
IF OBJECT_ID(N'[warehouses]', N'U') IS NULL
BEGIN
    CREATE TABLE [warehouses] (
        [Id] uniqueidentifier NOT NULL,
        [Code] nvarchar(40) NOT NULL,
        [Name] nvarchar(160) NOT NULL,
        [IsActive] bit NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_warehouses] PRIMARY KEY ([Id])
    );
    CREATE UNIQUE INDEX [IX_warehouses_Code] ON [warehouses] ([Code]);
END
IF OBJECT_ID(N'[inventory_lots]', N'U') IS NULL
BEGIN
    CREATE TABLE [inventory_lots] (
        [Id] uniqueidentifier NOT NULL,
        [InventoryItemId] uniqueidentifier NOT NULL,
        [WarehouseId] uniqueidentifier NOT NULL,
        [LotNumber] nvarchar(100) NOT NULL,
        [QuantityInitial] int NOT NULL,
        [QuantityAvailable] int NOT NULL,
        [QuantityReserved] int NOT NULL,
        [ReceivedAt] datetime2 NOT NULL,
        [ExpiresAt] date NULL,
        [Notes] nvarchar(max) NULL,
        [CreatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_inventory_lots] PRIMARY KEY ([Id])
    );
    CREATE INDEX [IX_inventory_lots_InventoryItemId_WarehouseId_ReceivedAt] ON [inventory_lots] ([InventoryItemId], [WarehouseId], [ReceivedAt]);
END
IF OBJECT_ID(N'[patient_part_batches]', N'U') IS NULL
BEGIN
    CREATE TABLE [patient_part_batches] (
        [Id] uniqueidentifier NOT NULL,
        [PatientId] uniqueidentifier NOT NULL,
        [WarehouseId] uniqueidentifier NOT NULL,
        [Status] nvarchar(40) NOT NULL,
        [Notes] nvarchar(max) NULL,
        [CreatedBy] uniqueidentifier NOT NULL,
        [ConfirmedBy] uniqueidentifier NULL,
        [ProcedureId] uniqueidentifier NULL,
        [CreatedAt] datetime2 NOT NULL,
        [ConfirmedAt] datetime2 NULL,
        [ClosedAt] datetime2 NULL,
        CONSTRAINT [PK_patient_part_batches] PRIMARY KEY ([Id])
    );
    CREATE INDEX [IX_patient_part_batches_PatientId_CreatedAt] ON [patient_part_batches] ([PatientId], [CreatedAt]);
END
IF OBJECT_ID(N'[patient_part_batch_items]', N'U') IS NULL
BEGIN
    CREATE TABLE [patient_part_batch_items] (
        [Id] uniqueidentifier NOT NULL,
        [PatientPartBatchId] uniqueidentifier NOT NULL,
        [InventoryItemId] uniqueidentifier NOT NULL,
        [InventoryLotId] uniqueidentifier NOT NULL,
        [Quantity] int NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_patient_part_batch_items] PRIMARY KEY ([Id])
    );
END
IF OBJECT_ID(N'[inventory_movements]', N'U') IS NULL
BEGIN
    CREATE TABLE [inventory_movements] (
        [Id] uniqueidentifier NOT NULL,
        [Type] nvarchar(40) NOT NULL,
        [InventoryItemId] uniqueidentifier NOT NULL,
        [WarehouseId] uniqueidentifier NOT NULL,
        [InventoryLotId] uniqueidentifier NULL,
        [PatientId] uniqueidentifier NULL,
        [PatientPartBatchId] uniqueidentifier NULL,
        [ProcedureId] uniqueidentifier NULL,
        [RelatedMovementId] uniqueidentifier NULL,
        [Quantity] int NOT NULL,
        [ActorId] uniqueidentifier NOT NULL,
        [Notes] nvarchar(1000) NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_inventory_movements] PRIMARY KEY ([Id])
    );
    CREATE INDEX [IX_inventory_movements_InventoryItemId_WarehouseId_CreatedAt] ON [inventory_movements] ([InventoryItemId], [WarehouseId], [CreatedAt]);
    CREATE INDEX [IX_inventory_movements_PatientId] ON [inventory_movements] ([PatientId]);
END
IF OBJECT_ID(N'[procedure_inventory_consumptions]', N'U') IS NULL
BEGIN
    CREATE TABLE [procedure_inventory_consumptions] (
        [Id] uniqueidentifier NOT NULL,
        [ProcedureId] uniqueidentifier NOT NULL,
        [InventoryItemId] uniqueidentifier NOT NULL,
        [InventoryLotId] uniqueidentifier NOT NULL,
        [WarehouseId] uniqueidentifier NOT NULL,
        [Quantity] int NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_procedure_inventory_consumptions] PRIMARY KEY ([Id])
    );
END
""");
    }

    private static async Task SeedInventoryAsync(AppDbContext db)
    {
        if (!await db.Warehouses.AnyAsync(x => x.Code == "sede"))
            db.Warehouses.Add(new Warehouse { Code = "sede", Name = "Warehouse Sede" });
        if (!await db.Warehouses.AnyAsync(x => x.Code == "este"))
            db.Warehouses.Add(new Warehouse { Code = "este", Name = "Warehouse Este" });

        if (await db.InventoryItems.AnyAsync()) return;

        var noSku = 1;
        foreach (var raw in InventoryCatalog)
        {
            var code = Clean(raw.Code);
            if (string.IsNullOrWhiteSpace(code) || code.Equals("N/A", StringComparison.OrdinalIgnoreCase))
                code = $"NO-SKU-{noSku++:0000}";
            if (await db.InventoryItems.AnyAsync(x => x.Code == code)) continue;
            db.InventoryItems.Add(new InventoryItem
            {
                Code = code,
                Description = Clean(raw.Description),
                Unit = "pieza",
                MinimumStock = 0,
                IsActive = true
            });
        }
    }

    private static string Clean(string? value) => (value ?? string.Empty).Replace('\u00A0', ' ').Trim();

    private static readonly (string? Code, string Description)[] InventoryCatalog =
    [
        ("DUR-HD-100", "Rodillera, Size 1"),
        ("DUR-HD-200", "Rodillera, Size 2"),
        ("DUR-HD-300", "Rodillera, Size 3"),
        ("DUR-HD-400", "Rodillera, Size 4"),
        (null, "Liner transtibial CON PIN, Size M"),
        ("ALL-5094-E", "Liner transtibial CON PIN, Size M+"),
        ("ALL-5096-E", "Liner transtibial CON PIN, Size Large"),
        ("ALL-5098-E", "Liner transtibial CON PIN, Size X Large"),
        ("N/A", "Liner transtibial SIN PIN, Size M"),
        ("N/A", "Liner transtibial SIN PIN, Size M+"),
        ("N/A", "Liner transtibial SIN PIN, Size Large"),
        ("N/A", "Liner transtibial SIN PIN, Size X Large"),
        ("ABLL-28-6", "Liner transfemoral CON PIN #28"),
        ("ABLL-32-6", "Liner transfemoral CON PIN #32"),
        ("ABLL-38-6", "Liner transfemoral CON PIN #38"),
        ("ABLL-44-6", "Liner transfemoral CON PIN #44"),
        ("PIM010C", "Liner transfemoral SIN PIN #28"),
        ("N/A", "Liner transfemoral SIN PIN #32"),
        ("N/A", "Liner transfemoral SIN PIN #38"),
        ("N/A", "Liner transfemoral SIN PIN #44"),
        ("1223A", "Placa base roscada de 4 orificios AL (4 hole base plate)"),
        ("3GEN-A", "Base de Lanzadera de Bloqueo (Shooter Lock)"),
        ("1217S", "Adaptador de 4 orificios, piramide macho (4 hole pyramid)"),
        ("1212S", "Abrazadera de Tubo 30 mm SS (Tube Clamp)"),
        ("1211S", "Conjunto de abrazadera de tubo SS (Tube Clamp Assembly)"),
        ("1231S", "Adaptador de pie prostetico SS (Sach Foot Adapter)"),
        ("1102=22L", "Pie Prostetico (Sach Foot) Izq #22"),
        ("1102=23L", "Pie Prostetico (Sach Foot) Izq #23"),
        ("1102=24L", "Pie Prostetico (Sach Foot) Izq #24"),
        ("1102=25L", "Pie Prostetico (Sach Foot) Izq #25"),
        ("1102=26L", "Pie Prostetico (Sach Foot) Izq #26"),
        ("1102=27L", "Pie Prostetico (Sach Foot) Izq #27"),
        ("1102=28L", "Pie Prostetico (Sach Foot) Izq #28"),
        ("1102=22R", "Pie Prostetico (Sach Foot) Dcho #22"),
        ("1102=23R", "Pie Prostetico (Sach Foot) Dcho #23"),
        ("1102=24R", "Pie Prostetico (Sach Foot) Dcho #24"),
        ("1102=25R", "Pie Prostetico (Sach Foot) Dcho #25"),
        ("1102=26R", "Pie Prostetico (Sach Foot) Dcho #26"),
        ("1102=27R", "Pie Prostetico (Sach Foot) Dcho #27"),
        ("1102=28R", "Pie Prostetico (Sach Foot) Dcho #28"),
        ("TES-100-L", "Test Belt izq S"),
        ("TES-200-L", "Test Belt izq M"),
        ("TES-300-L", "Test Belt izq L"),
        ("TES-400-L", "Test Belt izq XL"),
        ("TES-100-R", "Test Belt Dcho S"),
        ("TES-200-R", "Test Belt Dcho M"),
        ("TES-300-R", "Test Belt Dcho L"),
        ("TES-400-R", "Test Belt Dcho XL"),
        (null, "Double ended With piramid"),
        ("1201S", "Double ended"),
        ("1263", "Double endend adapter"),
        ("1219", "Sliding Tube Clamp"),
        ("1225S", "Rotacing Piramid with hole"),
        ("1214S", "Rotating Base 4 Hole"),
        (null, "Base Inclinada"),
        ("1231-1", "Bolt for Sacth foot"),
        ("1311S", "Activated Brake Knee"),
        ("1313A", "Manual Locking Knee"),
        ("1216S", "Rotacing Reciber"),
        ("1702T", "Rotacing Reciber"),
        ("1751T", "Variable Heigth Adapter")
    ];
}
