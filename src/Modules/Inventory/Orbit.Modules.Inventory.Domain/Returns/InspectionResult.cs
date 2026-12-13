using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Domain.Returns.Events;
using Orbit.Modules.Inventory.Domain.StockItems;

namespace Orbit.Modules.Inventory.Domain.Returns;

internal sealed class InspectionResult : AggregateRoot<InspectionResultId>
{
    public const int MaxNotesLength = 500;

    private InspectionResult()
    {
    }

    private InspectionResult(
        InspectionResultId id,
        Guid shipmentId,
        Guid subOrderId,
        Guid storeId,
        DateTimeOffset receivedAt,
        DateTimeOffset now)
        : base(id)
    {
        ShipmentId = shipmentId;
        SubOrderId = subOrderId;
        StoreId = storeId;
        Status = InspectionStatus.Pending;
        ReceivedAt = receivedAt;
        CreatedAt = now;
        UpdatedAt = now;
    }

    public Guid ShipmentId { get; private set; }

    public Guid SubOrderId { get; private set; }

    public Guid StoreId { get; private set; }

    public InspectionStatus Status { get; private set; }

    public StockItemId? StockItemId { get; private set; }

    public SkuId? SkuId { get; private set; }

    public Quantity? Quantity { get; private set; }

    public ItemCondition? Condition { get; private set; }

    public string? Notes { get; private set; }

    public Guid? InspectedByUserId { get; private set; }

    public DateTimeOffset ReceivedAt { get; private set; }

    public DateTimeOffset? InspectedAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Result<InspectionResult> RecordReceived(
        Guid shipmentId,
        Guid subOrderId,
        Guid storeId,
        DateTimeOffset receivedAt,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (shipmentId == Guid.Empty)
        {
            return ReturnErrors.InvalidShipmentId;
        }

        if (subOrderId == Guid.Empty)
        {
            return ReturnErrors.InvalidSubOrderId;
        }

        if (storeId == Guid.Empty)
        {
            return ReturnErrors.InvalidStoreId;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        return Result.Success(new InspectionResult(
            InspectionResultId.New(timeProvider),
            shipmentId,
            subOrderId,
            storeId,
            receivedAt,
            now));
    }

    public Result MarkRestocked(
        StockItemId stockItemId,
        SkuId skuId,
        Quantity quantity,
        int onHandAfter,
        int availableAfter,
        string? notes,
        Guid actorUserId,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(stockItemId);
        ArgumentNullException.ThrowIfNull(skuId);
        ArgumentNullException.ThrowIfNull(quantity);
        ArgumentNullException.ThrowIfNull(timeProvider);

        Result<string?> validation = ValidateInspectionInput(quantity, notes, actorUserId);
        if (validation.IsFailure)
        {
            return validation.Error;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Status = InspectionStatus.Restocked;
        StockItemId = stockItemId;
        SkuId = skuId;
        Quantity = quantity;
        Condition = ItemCondition.Good;
        Notes = validation.Value;
        InspectedByUserId = actorUserId;
        InspectedAt = now;
        UpdatedAt = now;

        RaiseDomainEvent(new ItemRestockedDomainEvent(
            Id,
            SubOrderId,
            ShipmentId,
            StoreId,
            stockItemId,
            skuId,
            quantity.Value,
            onHandAfter,
            availableAfter,
            timeProvider));

        return Result.Success();
    }

    public Result<DamagedStockEntry> MarkDamaged(
        StockItemId stockItemId,
        SkuId skuId,
        WarehouseId warehouseId,
        Quantity quantity,
        string? notes,
        Guid actorUserId,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(stockItemId);
        ArgumentNullException.ThrowIfNull(skuId);
        ArgumentNullException.ThrowIfNull(warehouseId);
        ArgumentNullException.ThrowIfNull(quantity);
        ArgumentNullException.ThrowIfNull(timeProvider);

        Result<string?> validation = ValidateInspectionInput(quantity, notes, actorUserId);
        if (validation.IsFailure)
        {
            return validation.Error;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Status = InspectionStatus.MarkedDamaged;
        StockItemId = stockItemId;
        SkuId = skuId;
        Quantity = quantity;
        Condition = ItemCondition.Damaged;
        Notes = validation.Value;
        InspectedByUserId = actorUserId;
        InspectedAt = now;
        UpdatedAt = now;

        DamagedStockEntry entry = DamagedStockEntry.Create(
            Id,
            stockItemId,
            StoreId,
            skuId,
            warehouseId,
            SubOrderId,
            ShipmentId,
            quantity,
            validation.Value,
            actorUserId,
            timeProvider);

        RaiseDomainEvent(new ItemMarkedDamagedDomainEvent(
            Id,
            entry.Id,
            SubOrderId,
            ShipmentId,
            StoreId,
            stockItemId,
            skuId,
            quantity.Value,
            validation.Value,
            timeProvider));

        return Result.Success(entry);
    }

    private Result<string?> ValidateInspectionInput(Quantity quantity, string? notes, Guid actorUserId)
    {
        if (Status != InspectionStatus.Pending)
        {
            return ReturnErrors.AlreadyInspected;
        }

        if (actorUserId == Guid.Empty)
        {
            return ReturnErrors.InvalidActorId;
        }

        if (quantity.IsZero)
        {
            return ReturnErrors.InvalidQuantity;
        }

        string? trimmedNotes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        if (trimmedNotes is not null && trimmedNotes.Length > MaxNotesLength)
        {
            return ReturnErrors.NotesTooLong;
        }

        return Result.Success(trimmedNotes);
    }
}
