using Microsoft.EntityFrameworkCore;
using ProtoScanner.Api.Contracts;
using ProtoScanner.Api.Data;
using ProtoScanner.Api.Domain;

namespace ProtoScanner.Api.Services;

public class InventoryService(AppDbContext db, IntegrationService integration)
{
    public async Task<InventoryLot> ReceiveAsync(InventoryReceiptRequest request, Guid actorId, string actor)
    {
        if (request.Quantity <= 0) throw new InvalidOperationException("La cantidad debe ser mayor que cero.");
        var item = await db.InventoryItems.FindAsync(request.ItemId) ?? throw new InvalidOperationException("El item no existe.");
        var warehouse = await db.Warehouses.FindAsync(request.WarehouseId) ?? throw new InvalidOperationException("El warehouse no existe.");

        var lot = new InventoryLot
        {
            InventoryItemId = item.Id,
            WarehouseId = warehouse.Id,
            LotNumber = string.IsNullOrWhiteSpace(request.LotNumber) ? $"LOT-{DateTime.UtcNow:yyyyMMddHHmmss}" : request.LotNumber.Trim(),
            QuantityInitial = request.Quantity,
            QuantityAvailable = request.Quantity,
            ReceivedAt = request.ReceivedAt ?? DateTime.UtcNow,
            ExpiresAt = request.ExpiresAt,
            Notes = request.Notes
        };
        db.InventoryLots.Add(lot);
        AddMovement(InventoryMovementType.Receipt, item.Id, warehouse.Id, lot.Id, request.Quantity, actorId, request.Notes ?? "Entrada de inventario.");
        integration.Audit(actorId, actor, "inventory_lots", lot.Id, "INSERT", $"Entrada de {request.Quantity} {item.Unit} de {item.Code}.");
        integration.Queue("inventory.received", new { entityId = lot.Id, itemId = item.Id, item.Code, warehouseId = warehouse.Id, warehouseCode = warehouse.Code, request.Quantity, lot.ReceivedAt });
        await QueueLowStockIfNeeded(item.Id);
        return lot;
    }

    public async Task IssueAsync(InventoryIssueRequest request, Guid actorId, string actor)
    {
        if (request.Quantity <= 0) throw new InvalidOperationException("La cantidad debe ser mayor que cero.");
        var item = await db.InventoryItems.FindAsync(request.ItemId) ?? throw new InvalidOperationException("El item no existe.");
        var warehouse = await db.Warehouses.FindAsync(request.WarehouseId) ?? throw new InvalidOperationException("El warehouse no existe.");
        var allocations = await AllocateAvailableLots(request.ItemId, request.WarehouseId, request.Quantity);
        foreach (var (lot, quantity) in allocations)
        {
            lot.QuantityAvailable -= quantity;
            AddMovement(InventoryMovementType.Issue, item.Id, warehouse.Id, lot.Id, quantity, actorId, request.Notes ?? "Salida FIFO.", request.PatientId, null, request.ProcedureId);
            if (request.ProcedureId.HasValue)
            {
                db.ProcedureInventoryConsumptions.Add(new ProcedureInventoryConsumption
                {
                    ProcedureId = request.ProcedureId.Value,
                    InventoryItemId = item.Id,
                    InventoryLotId = lot.Id,
                    WarehouseId = warehouse.Id,
                    Quantity = quantity
                });
            }
        }
        integration.Audit(actorId, actor, "inventory_movements", item.Id, "ISSUE", $"Salida FIFO de {request.Quantity} {item.Unit} de {item.Code}.");
        integration.Queue("inventory.issued", new { itemId = item.Id, item.Code, warehouseId = warehouse.Id, warehouseCode = warehouse.Code, request.PatientId, request.ProcedureId, request.Quantity });
        await QueueLowStockIfNeeded(item.Id);
    }

    public async Task TransferAsync(InventoryTransferRequest request, Guid actorId, string actor)
    {
        if (request.Quantity <= 0) throw new InvalidOperationException("La cantidad debe ser mayor que cero.");
        if (request.SourceWarehouseId == request.DestinationWarehouseId) throw new InvalidOperationException("El origen y destino deben ser diferentes.");
        var item = await db.InventoryItems.FindAsync(request.ItemId) ?? throw new InvalidOperationException("El item no existe.");
        var source = await db.Warehouses.FindAsync(request.SourceWarehouseId) ?? throw new InvalidOperationException("El warehouse origen no existe.");
        var destination = await db.Warehouses.FindAsync(request.DestinationWarehouseId) ?? throw new InvalidOperationException("El warehouse destino no existe.");
        var allocations = await AllocateAvailableLots(request.ItemId, request.SourceWarehouseId, request.Quantity);

        foreach (var (sourceLot, quantity) in allocations)
        {
            sourceLot.QuantityAvailable -= quantity;
            var outMovement = AddMovement(InventoryMovementType.TransferOut, item.Id, source.Id, sourceLot.Id, quantity, actorId, request.Notes ?? "Transferencia de salida.");
            var destinationLot = new InventoryLot
            {
                InventoryItemId = item.Id,
                WarehouseId = destination.Id,
                LotNumber = sourceLot.LotNumber,
                QuantityInitial = quantity,
                QuantityAvailable = quantity,
                ReceivedAt = DateTime.UtcNow,
                ExpiresAt = sourceLot.ExpiresAt,
                Notes = $"Transferido desde {source.Code}. {request.Notes}".Trim()
            };
            db.InventoryLots.Add(destinationLot);
            AddMovement(InventoryMovementType.TransferIn, item.Id, destination.Id, destinationLot.Id, quantity, actorId, request.Notes ?? "Transferencia de entrada.", relatedMovementId: outMovement.Id);
        }

        integration.Audit(actorId, actor, "inventory_movements", item.Id, "TRANSFER", $"Transferencia FIFO de {request.Quantity} {item.Unit} de {source.Code} a {destination.Code}.");
        integration.Queue("inventory.transferred", new { itemId = item.Id, item.Code, sourceWarehouseId = source.Id, sourceWarehouseCode = source.Code, destinationWarehouseId = destination.Id, destinationWarehouseCode = destination.Code, request.Quantity });
        await QueueLowStockIfNeeded(item.Id);
    }

    public async Task AdjustAsync(InventoryAdjustmentRequest request, Guid actorId, string actor)
    {
        if (request.QuantityDelta == 0) throw new InvalidOperationException("El ajuste no puede ser cero.");
        if (string.IsNullOrWhiteSpace(request.Notes)) throw new InvalidOperationException("La nota del ajuste es obligatoria.");
        var item = await db.InventoryItems.FindAsync(request.ItemId) ?? throw new InvalidOperationException("El item no existe.");
        var warehouse = await db.Warehouses.FindAsync(request.WarehouseId) ?? throw new InvalidOperationException("El warehouse no existe.");

        if (request.QuantityDelta > 0)
        {
            var lot = new InventoryLot
            {
                InventoryItemId = item.Id,
                WarehouseId = warehouse.Id,
                LotNumber = $"ADJ-{DateTime.UtcNow:yyyyMMddHHmmss}",
                QuantityInitial = request.QuantityDelta,
                QuantityAvailable = request.QuantityDelta,
                Notes = request.Notes
            };
            db.InventoryLots.Add(lot);
            AddMovement(InventoryMovementType.Adjustment, item.Id, warehouse.Id, lot.Id, request.QuantityDelta, actorId, request.Notes);
        }
        else
        {
            var removeQuantity = Math.Abs(request.QuantityDelta);
            var allocations = await AllocateAvailableLots(request.ItemId, request.WarehouseId, removeQuantity);
            foreach (var (lot, quantity) in allocations)
            {
                lot.QuantityAvailable -= quantity;
                AddMovement(InventoryMovementType.Adjustment, item.Id, warehouse.Id, lot.Id, -quantity, actorId, request.Notes);
            }
        }

        integration.Audit(actorId, actor, "inventory_movements", item.Id, "ADJUST", $"Ajuste de inventario {request.QuantityDelta} para {item.Code}.");
        integration.Queue("inventory.adjusted", new { itemId = item.Id, item.Code, warehouseId = warehouse.Id, warehouseCode = warehouse.Code, request.QuantityDelta });
        await QueueLowStockIfNeeded(item.Id);
    }

    public async Task<PatientPartBatch> CreateBatchAsync(Guid patientId, PatientPartBatchRequest request, Guid actorId, string actor)
    {
        if (!request.Items.Any()) throw new InvalidOperationException("Agrega al menos una pieza al batch.");
        if (request.Items.Any(x => x.Quantity <= 0)) throw new InvalidOperationException("Todas las cantidades deben ser mayores que cero.");
        if (!await db.Patients.AnyAsync(x => x.Id == patientId)) throw new InvalidOperationException("El paciente no existe.");
        var warehouse = await db.Warehouses.FindAsync(request.WarehouseId) ?? throw new InvalidOperationException("El warehouse no existe.");

        var batch = new PatientPartBatch
        {
            PatientId = patientId,
            WarehouseId = warehouse.Id,
            Notes = request.Notes,
            CreatedBy = actorId
        };
        db.PatientPartBatches.Add(batch);

        foreach (var line in request.Items.GroupBy(x => x.ItemId).Select(x => new PatientPartBatchLineRequest(x.Key, x.Sum(y => y.Quantity))))
        {
            var item = await db.InventoryItems.FindAsync(line.ItemId) ?? throw new InvalidOperationException("Uno de los items no existe.");
            var allocations = await AllocateAvailableLots(line.ItemId, request.WarehouseId, line.Quantity);
            foreach (var (lot, quantity) in allocations)
            {
                lot.QuantityAvailable -= quantity;
                lot.QuantityReserved += quantity;
                db.PatientPartBatchItems.Add(new PatientPartBatchItem
                {
                    PatientPartBatchId = batch.Id,
                    InventoryItemId = item.Id,
                    InventoryLotId = lot.Id,
                    Quantity = quantity
                });
                AddMovement(InventoryMovementType.Reservation, item.Id, warehouse.Id, lot.Id, quantity, actorId, request.Notes ?? "Reserva para paciente.", patientId, batch.Id);
            }
            await QueueLowStockIfNeeded(item.Id);
        }

        integration.Audit(actorId, actor, "patient_part_batches", batch.Id, "RESERVE", $"Batch de piezas reservado para paciente {patientId}.");
        integration.Queue("patient.parts.batch.created", new { entityId = batch.Id, patientId, warehouseId = warehouse.Id, warehouseCode = warehouse.Code, status = batch.Status, itemCount = request.Items.Count });
        integration.Queue("inventory.reserved", new { entityId = batch.Id, patientId, warehouseId = warehouse.Id, warehouseCode = warehouse.Code, lines = request.Items });
        return batch;
    }

    public async Task ConfirmBatchAsync(Guid patientId, Guid batchId, PatientPartBatchConfirmRequest request, Guid actorId, string actor)
    {
        var batch = await LoadBatch(patientId, batchId);
        if (batch.Status != PatientPartBatchStatus.Reservado) throw new InvalidOperationException("Solo se pueden confirmar batches reservados.");
        if (request.ProcedureId.HasValue && !await db.Procedures.AnyAsync(x => x.Id == request.ProcedureId && x.PatientId == patientId))
            throw new InvalidOperationException("El procedimiento no pertenece al paciente.");

        foreach (var item in batch.Items)
        {
            item.InventoryLot.QuantityReserved -= item.Quantity;
            AddMovement(InventoryMovementType.Confirmation, item.InventoryItemId, batch.WarehouseId, item.InventoryLotId, item.Quantity, actorId, request.Notes ?? "Batch confirmado.", patientId, batch.Id, request.ProcedureId);
            if (request.ProcedureId.HasValue)
            {
                db.ProcedureInventoryConsumptions.Add(new ProcedureInventoryConsumption
                {
                    ProcedureId = request.ProcedureId.Value,
                    InventoryItemId = item.InventoryItemId,
                    InventoryLotId = item.InventoryLotId,
                    WarehouseId = batch.WarehouseId,
                    Quantity = item.Quantity
                });
            }
        }
        batch.Status = PatientPartBatchStatus.Confirmado;
        batch.ConfirmedAt = DateTime.UtcNow;
        batch.ConfirmedBy = actorId;
        batch.ClosedAt = DateTime.UtcNow;
        batch.ProcedureId = request.ProcedureId;
        integration.Audit(actorId, actor, "patient_part_batches", batch.Id, "CONFIRM", "Batch de piezas confirmado.");
        integration.Queue("patient.parts.batch.confirmed", new { entityId = batch.Id, patientId, batch.WarehouseId, status = batch.Status, request.ProcedureId });
    }

    public async Task ReturnBatchAsync(Guid patientId, Guid batchId, Guid actorId, string actor, bool cancel)
    {
        var batch = await LoadBatch(patientId, batchId);
        if (batch.Status != PatientPartBatchStatus.Reservado) throw new InvalidOperationException("Solo se pueden devolver o cancelar batches reservados.");
        foreach (var item in batch.Items)
        {
            item.InventoryLot.QuantityReserved -= item.Quantity;
            item.InventoryLot.QuantityAvailable += item.Quantity;
            AddMovement(cancel ? InventoryMovementType.Adjustment : InventoryMovementType.Return, item.InventoryItemId, batch.WarehouseId, item.InventoryLotId, item.Quantity, actorId, cancel ? "Batch cancelado." : "Batch devuelto.", patientId, batch.Id);
        }
        batch.Status = cancel ? PatientPartBatchStatus.Cancelado : PatientPartBatchStatus.Devuelto;
        batch.ClosedAt = DateTime.UtcNow;
        integration.Audit(actorId, actor, "patient_part_batches", batch.Id, cancel ? "CANCEL" : "RETURN", cancel ? "Batch cancelado." : "Batch devuelto.");
        integration.Queue("inventory.returned", new { entityId = batch.Id, patientId, batch.WarehouseId, status = batch.Status });
    }

    private async Task<PatientPartBatch> LoadBatch(Guid patientId, Guid batchId) =>
        await db.PatientPartBatches
            .Include(x => x.Items).ThenInclude(x => x.InventoryItem)
            .Include(x => x.Items).ThenInclude(x => x.InventoryLot)
            .FirstOrDefaultAsync(x => x.Id == batchId && x.PatientId == patientId)
        ?? throw new InvalidOperationException("El batch no existe.");

    private async Task<List<(InventoryLot Lot, int Quantity)>> AllocateAvailableLots(Guid itemId, Guid warehouseId, int quantity)
    {
        var lots = await db.InventoryLots
            .Where(x => x.InventoryItemId == itemId && x.WarehouseId == warehouseId && x.QuantityAvailable > 0)
            .OrderBy(x => x.ReceivedAt)
            .ThenBy(x => x.CreatedAt)
            .ToListAsync();
        var available = lots.Sum(x => x.QuantityAvailable);
        if (available < quantity) throw new InvalidOperationException($"Stock insuficiente. Disponible: {available}, solicitado: {quantity}.");

        var remaining = quantity;
        var result = new List<(InventoryLot Lot, int Quantity)>();
        foreach (var lot in lots)
        {
            if (remaining <= 0) break;
            var take = Math.Min(lot.QuantityAvailable, remaining);
            result.Add((lot, take));
            remaining -= take;
        }
        return result;
    }

    private InventoryMovement AddMovement(InventoryMovementType type, Guid itemId, Guid warehouseId, Guid? lotId, int quantity, Guid actorId, string notes, Guid? patientId = null, Guid? batchId = null, Guid? procedureId = null, Guid? relatedMovementId = null)
    {
        var movement = new InventoryMovement
        {
            Type = type,
            InventoryItemId = itemId,
            WarehouseId = warehouseId,
            InventoryLotId = lotId,
            Quantity = quantity,
            ActorId = actorId,
            Notes = notes,
            PatientId = patientId,
            PatientPartBatchId = batchId,
            ProcedureId = procedureId,
            RelatedMovementId = relatedMovementId
        };
        db.InventoryMovements.Add(movement);
        return movement;
    }

    private async Task QueueLowStockIfNeeded(Guid itemId)
    {
        var item = await db.InventoryItems.FindAsync(itemId);
        if (item is null || item.MinimumStock <= 0) return;
        var available = await db.InventoryLots.Where(x => x.InventoryItemId == itemId).SumAsync(x => x.QuantityAvailable);
        if (available <= item.MinimumStock)
            integration.Queue("inventory.low_stock", new { itemId = item.Id, item.Code, item.Description, available, item.MinimumStock });
    }
}
