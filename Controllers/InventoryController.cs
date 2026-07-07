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
public class InventoryController(AppDbContext db, InventoryService inventory, IntegrationService integration) : ControllerBase
{
    private Guid UserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private string Actor => User.Identity?.Name ?? "Usuario";
    private const string InventoryWriters = $"{Roles.Admin},{Roles.Inventory}";
    private const string BatchWriters = $"{Roles.Admin},{Roles.Inventory},{Roles.Doctor}";

    [HttpGet("inventory/warehouses")]
    public async Task<List<WarehouseResponse>> Warehouses() =>
        await db.Warehouses.AsNoTracking().OrderBy(x => x.Name)
            .Select(x => new WarehouseResponse(x.Id, x.Code, x.Name, x.IsActive)).ToListAsync();

    [HttpGet("inventory/items")]
    public async Task<List<InventoryItemResponse>> Items([FromQuery] string? search)
    {
        var query = db.InventoryItems.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var value = search.Trim();
            query = query.Where(x => x.Code.Contains(value) || x.Description.Contains(value));
        }
        return await query.OrderBy(x => x.Description).Take(500)
            .Select(x => new InventoryItemResponse(x.Id, x.Code, x.Description, x.Unit, x.MinimumStock, x.IsActive, x.CreatedAt))
            .ToListAsync();
    }

    [HttpPost("inventory/items")]
    [Authorize(Roles = InventoryWriters)]
    public async Task<IActionResult> CreateItem(InventoryItemRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Code) || string.IsNullOrWhiteSpace(request.Description))
            return BadRequest(new { message = "Código y descripción son obligatorios." });
        var code = request.Code.Trim().ToUpperInvariant();
        if (await db.InventoryItems.AnyAsync(x => x.Code == code))
            return Conflict(new { message = "Ya existe un item con ese código." });
        var item = new InventoryItem
        {
            Code = code,
            Description = request.Description.Trim(),
            Unit = string.IsNullOrWhiteSpace(request.Unit) ? "pieza" : request.Unit.Trim(),
            MinimumStock = Math.Max(0, request.MinimumStock),
            IsActive = request.IsActive
        };
        db.InventoryItems.Add(item);
        integration.Audit(UserId, Actor, "inventory_items", item.Id, "INSERT", $"Item de inventario creado: {item.Code}.");
        integration.Queue("inventory.item.created", new { entityId = item.Id, item.Code, item.Description, item.Unit, item.MinimumStock });
        await db.SaveChangesAsync();
        return Ok(new InventoryItemResponse(item.Id, item.Code, item.Description, item.Unit, item.MinimumStock, item.IsActive, item.CreatedAt));
    }

    [HttpGet("inventory/summary")]
    public async Task<List<InventorySummaryResponse>> Summary([FromQuery] Guid? warehouseId, [FromQuery] string? search)
    {
        var items = db.InventoryItems.AsNoTracking().Where(x => x.IsActive);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var value = search.Trim();
            items = items.Where(x => x.Code.Contains(value) || x.Description.Contains(value));
        }
        var itemList = await items.OrderBy(x => x.Description).Take(500).ToListAsync();
        var itemIds = itemList.Select(x => x.Id).ToList();
        var stocks = await db.InventoryLots.AsNoTracking()
            .Include(x => x.Warehouse)
            .Where(x => itemIds.Contains(x.InventoryItemId) && (!warehouseId.HasValue || x.WarehouseId == warehouseId.Value))
            .GroupBy(x => new { x.InventoryItemId, x.WarehouseId, x.Warehouse.Code, x.Warehouse.Name })
            .Select(x => new
            {
                x.Key.InventoryItemId,
                x.Key.WarehouseId,
                WarehouseCode = x.Key.Code,
                WarehouseName = x.Key.Name,
                Available = x.Sum(y => y.QuantityAvailable),
                Reserved = x.Sum(y => y.QuantityReserved)
            }).ToListAsync();

        return itemList.Select(item =>
        {
            var rows = stocks.Where(x => x.InventoryItemId == item.Id).ToList();
            var available = rows.Sum(x => x.Available);
            var reserved = rows.Sum(x => x.Reserved);
            return new InventorySummaryResponse(
                item.Id, item.Code, item.Description, item.Unit, item.MinimumStock, available, reserved, available + reserved,
                item.MinimumStock > 0 && available <= item.MinimumStock,
                rows.Select(x => new InventoryWarehouseStockResponse(x.WarehouseId, x.WarehouseCode, x.WarehouseName, x.Available, x.Reserved)).ToList());
        }).ToList();
    }

    [HttpGet("inventory/lots")]
    public async Task<List<InventoryLotResponse>> Lots([FromQuery] Guid? itemId, [FromQuery] Guid? warehouseId)
    {
        var query = db.InventoryLots.AsNoTracking().Include(x => x.InventoryItem).Include(x => x.Warehouse).AsQueryable();
        if (itemId.HasValue) query = query.Where(x => x.InventoryItemId == itemId);
        if (warehouseId.HasValue) query = query.Where(x => x.WarehouseId == warehouseId);
        return await query.OrderBy(x => x.ReceivedAt).ThenBy(x => x.CreatedAt).Take(500)
            .Select(x => new InventoryLotResponse(x.Id, x.InventoryItemId, x.InventoryItem.Code, x.InventoryItem.Description, x.WarehouseId, x.Warehouse.Code, x.LotNumber, x.QuantityInitial, x.QuantityAvailable, x.QuantityReserved, x.ReceivedAt, x.ExpiresAt, x.Notes))
            .ToListAsync();
    }

    [HttpPost("inventory/receipts")]
    [Authorize(Roles = InventoryWriters)]
    public async Task<IActionResult> Receive(InventoryReceiptRequest request)
    {
        try
        {
            var lot = await inventory.ReceiveAsync(request, UserId, Actor);
            await db.SaveChangesAsync();
            return Ok(new { lot.Id });
        }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("inventory/issues")]
    [Authorize(Roles = InventoryWriters)]
    public async Task<IActionResult> Issue(InventoryIssueRequest request)
    {
        try
        {
            await inventory.IssueAsync(request, UserId, Actor);
            await db.SaveChangesAsync();
            return NoContent();
        }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("inventory/transfers")]
    [Authorize(Roles = InventoryWriters)]
    public async Task<IActionResult> Transfer(InventoryTransferRequest request)
    {
        try
        {
            await inventory.TransferAsync(request, UserId, Actor);
            await db.SaveChangesAsync();
            return NoContent();
        }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("inventory/adjustments")]
    [Authorize(Roles = InventoryWriters)]
    public async Task<IActionResult> Adjust(InventoryAdjustmentRequest request)
    {
        try
        {
            await inventory.AdjustAsync(request, UserId, Actor);
            await db.SaveChangesAsync();
            return NoContent();
        }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpGet("inventory/movements")]
    public async Task<List<InventoryMovementResponse>> Movements([FromQuery] Guid? warehouseId, [FromQuery] Guid? itemId, [FromQuery] int take = 200)
    {
        var query = db.InventoryMovements.AsNoTracking().Include(x => x.InventoryItem).Include(x => x.Warehouse).AsQueryable();
        if (warehouseId.HasValue) query = query.Where(x => x.WarehouseId == warehouseId);
        if (itemId.HasValue) query = query.Where(x => x.InventoryItemId == itemId);
        return await query.OrderByDescending(x => x.CreatedAt).Take(Math.Clamp(take, 1, 500))
            .Select(x => new InventoryMovementResponse(x.Id, x.Type, x.InventoryItemId, x.InventoryItem.Code, x.InventoryItem.Description, x.WarehouseId, x.Warehouse.Code, x.PatientId, x.PatientPartBatchId, x.ProcedureId, x.Quantity, x.Notes, x.CreatedAt))
            .ToListAsync();
    }

    [HttpGet("patients/{patientId:guid}/part-batches")]
    public async Task<List<PatientPartBatchResponse>> PatientBatches(Guid patientId) =>
        await db.PatientPartBatches.AsNoTracking()
            .Include(x => x.Warehouse)
            .Include(x => x.Items).ThenInclude(x => x.InventoryItem)
            .Include(x => x.Items).ThenInclude(x => x.InventoryLot)
            .Where(x => x.PatientId == patientId)
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => new PatientPartBatchResponse(
                x.Id, x.PatientId, x.WarehouseId, x.Warehouse.Code, x.Warehouse.Name, x.Status, x.Notes, x.CreatedAt, x.ConfirmedAt, x.ClosedAt,
                x.Items.Select(i => new PatientPartBatchItemResponse(i.Id, i.InventoryItemId, i.InventoryItem.Code, i.InventoryItem.Description, i.InventoryLotId, i.InventoryLot.LotNumber, i.Quantity)).ToList()))
            .ToListAsync();

    [HttpPost("patients/{patientId:guid}/part-batches")]
    [Authorize(Roles = BatchWriters)]
    public async Task<IActionResult> CreateBatch(Guid patientId, PatientPartBatchRequest request)
    {
        try
        {
            var batch = await inventory.CreateBatchAsync(patientId, request, UserId, Actor);
            await db.SaveChangesAsync();
            return Ok(new { batch.Id });
        }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("patients/{patientId:guid}/part-batches/{batchId:guid}/confirm")]
    [Authorize(Roles = BatchWriters)]
    public async Task<IActionResult> ConfirmBatch(Guid patientId, Guid batchId, PatientPartBatchConfirmRequest request)
    {
        try
        {
            await inventory.ConfirmBatchAsync(patientId, batchId, request, UserId, Actor);
            await db.SaveChangesAsync();
            return NoContent();
        }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("patients/{patientId:guid}/part-batches/{batchId:guid}/return")]
    [Authorize(Roles = BatchWriters)]
    public async Task<IActionResult> ReturnBatch(Guid patientId, Guid batchId)
    {
        try
        {
            await inventory.ReturnBatchAsync(patientId, batchId, UserId, Actor, cancel: false);
            await db.SaveChangesAsync();
            return NoContent();
        }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("patients/{patientId:guid}/part-batches/{batchId:guid}/cancel")]
    [Authorize(Roles = BatchWriters)]
    public async Task<IActionResult> CancelBatch(Guid patientId, Guid batchId)
    {
        try
        {
            await inventory.ReturnBatchAsync(patientId, batchId, UserId, Actor, cancel: true);
            await db.SaveChangesAsync();
            return NoContent();
        }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }
}
