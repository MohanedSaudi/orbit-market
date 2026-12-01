using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Domain.StockItems.Events;

namespace Orbit.Modules.Inventory.Domain.StockItems;

internal sealed class StockItem : AggregateRoot<StockItemId>
{
    public const int MaxSkuCodeLength = 64;

    private readonly List<StockAdjustment> _adjustments = [];

    private StockItem()
    {
        SkuId = null!;
        WarehouseId = null!;
        SkuCode = string.Empty;
        OnHand = Quantity.Zero;
        Reserved = Quantity.Zero;
    }

    private StockItem(
        StockItemId id,
        Guid storeId,
        SkuId skuId,
        WarehouseId warehouseId,
        string skuCode,
        Quantity onHand,
        int lowStockThreshold,
        DateTimeOffset createdAt)
        : base(id)
    {
        StoreId = storeId;
        SkuId = skuId;
        WarehouseId = warehouseId;
        SkuCode = skuCode;
        OnHand = onHand;
        Reserved = Quantity.Zero;
        LowStockThreshold = lowStockThreshold;
        IsActive = true;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    public Guid StoreId { get; private set; }

    public SkuId SkuId { get; private set; }

    public WarehouseId WarehouseId { get; private set; }

    public string SkuCode { get; private set; }

    public Quantity OnHand { get; private set; }

    public Quantity Reserved { get; private set; }

    public Quantity Available => Quantity.Create(OnHand.Value - Reserved.Value).Value;

    public int LowStockThreshold { get; private set; }

    public bool IsActive { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyCollection<StockAdjustment> Adjustments => _adjustments.AsReadOnly();

    public static Result<StockItem> Create(
        Guid storeId,
        SkuId skuId,
        WarehouseId warehouseId,
        string skuCode,
        Quantity initialOnHand,
        int lowStockThreshold,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(skuId);
        ArgumentNullException.ThrowIfNull(warehouseId);
        ArgumentNullException.ThrowIfNull(initialOnHand);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (storeId == Guid.Empty)
        {
            return StockErrors.InvalidStoreId;
        }

        string trimmedSku = skuCode?.Trim() ?? string.Empty;
        if (trimmedSku.Length is 0 or > MaxSkuCodeLength)
        {
            return StockErrors.InvalidSkuCode;
        }

        if (lowStockThreshold < 0)
        {
            return StockErrors.InvalidThreshold;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        StockItem item = new(
            StockItemId.New(timeProvider),
            storeId,
            skuId,
            warehouseId,
            trimmedSku,
            initialOnHand,
            lowStockThreshold,
            now);

        if (initialOnHand.Value > 0)
        {
            item._adjustments.Add(StockAdjustment.Record(
                item.Id,
                initialOnHand.Value,
                onHandBefore: 0,
                onHandAfter: initialOnHand.Value,
                AdjustmentReason.InitialStock,
                reference: null,
                actorUserId: null,
                timeProvider));
        }

        return Result.Success(item);
    }

    public Result Reserve(Quantity quantity, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(quantity);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (!IsActive)
        {
            return StockErrors.StockItemInactive;
        }

        if (quantity.IsZero)
        {
            return StockErrors.InvalidQuantity;
        }

        if (Available < quantity)
        {
            return StockErrors.InsufficientStock;
        }

        int availableBefore = Available.Value;
        Result<Quantity> nextReserved = Reserved.Add(quantity);
        if (nextReserved.IsFailure)
        {
            return StockErrors.InvalidQuantity;
        }

        Reserved = nextReserved.Value;
        UpdatedAt = timeProvider.GetUtcNow();

        RaiseLowStockIfCrossed(availableBefore, timeProvider);
        return Result.Success();
    }

    public Result CommitReservation(Quantity quantity, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(quantity);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (quantity.IsZero)
        {
            return StockErrors.InvalidQuantity;
        }

        if (Reserved < quantity || OnHand < quantity)
        {
            return StockErrors.InsufficientReservedStock;
        }

        Reserved = Reserved.Subtract(quantity).Value;
        OnHand = OnHand.Subtract(quantity).Value;
        UpdatedAt = timeProvider.GetUtcNow();
        return Result.Success();
    }

    public Result ReleaseReservation(Quantity quantity, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(quantity);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (quantity.IsZero)
        {
            return StockErrors.InvalidQuantity;
        }

        if (Reserved < quantity)
        {
            return StockErrors.InsufficientReservedStock;
        }

        Reserved = Reserved.Subtract(quantity).Value;
        UpdatedAt = timeProvider.GetUtcNow();
        return Result.Success();
    }

    public Result<StockAdjustment> Adjust(
        int delta,
        AdjustmentReason reason,
        string? reference,
        Guid? actorUserId,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (delta == 0)
        {
            return StockErrors.ZeroAdjustment;
        }

        long nextOnHandLong = (long)OnHand.Value + delta;
        if (nextOnHandLong > int.MaxValue)
        {
            return StockErrors.InvalidQuantity;
        }

        if (nextOnHandLong < Reserved.Value)
        {
            return StockErrors.AdjustmentWouldMakeAvailableNegative;
        }

        int onHandBefore = OnHand.Value;
        int availableBefore = Available.Value;
        OnHand = Quantity.Create((int)nextOnHandLong).Value;
        UpdatedAt = timeProvider.GetUtcNow();

        StockAdjustment adjustment = StockAdjustment.Record(
            Id,
            delta,
            onHandBefore,
            OnHand.Value,
            reason,
            reference,
            actorUserId,
            timeProvider);
        _adjustments.Add(adjustment);

        RaiseDomainEvent(new StockAdjustedDomainEvent(
            Id,
            StoreId,
            SkuId,
            delta,
            OnHand.Value,
            Available.Value,
            reason,
            timeProvider));

        if (delta < 0)
        {
            RaiseLowStockIfCrossed(availableBefore, timeProvider);
        }

        return Result.Success(adjustment);
    }

    public Result<StockAdjustment> Restock(
        Quantity quantity,
        string? reference,
        Guid? actorUserId,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(quantity);
        ArgumentNullException.ThrowIfNull(timeProvider);

        return quantity.IsZero
            ? StockErrors.InvalidQuantity
            : Adjust(quantity.Value, AdjustmentReason.ReturnedGood, reference, actorUserId, timeProvider);
    }

    public Result UpdateLowStockThreshold(int threshold, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (threshold < 0)
        {
            return StockErrors.InvalidThreshold;
        }

        int previousThreshold = LowStockThreshold;
        LowStockThreshold = threshold;
        UpdatedAt = timeProvider.GetUtcNow();

        if (Available.Value <= LowStockThreshold && Available.Value > previousThreshold)
        {
            RaiseDomainEvent(new StockLowDomainEvent(Id, StoreId, SkuId, Available.Value, LowStockThreshold, timeProvider));
        }

        return Result.Success();
    }

    public void Deactivate(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        IsActive = false;
        UpdatedAt = timeProvider.GetUtcNow();
    }

    public void Activate(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        IsActive = true;
        UpdatedAt = timeProvider.GetUtcNow();
    }

    private void RaiseLowStockIfCrossed(int availableBefore, TimeProvider timeProvider)
    {
        if (availableBefore > LowStockThreshold && Available.Value <= LowStockThreshold)
        {
            RaiseDomainEvent(new StockLowDomainEvent(Id, StoreId, SkuId, Available.Value, LowStockThreshold, timeProvider));
        }
    }
}
