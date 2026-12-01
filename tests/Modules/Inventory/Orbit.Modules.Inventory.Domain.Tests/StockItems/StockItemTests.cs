using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Domain.StockItems;
using Orbit.Modules.Inventory.Domain.StockItems.Events;

namespace Orbit.Modules.Inventory.Domain.Tests.StockItems;

public sealed class StockItemTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Reserve_WhenAvailableIs1AndAttemptingToReserve2_ReturnsInsufficientStock()
    {
        FakeTimeProvider clock = new(BaseTime);
        StockItem item = CreateStockItem(clock, initialOnHand: 1, lowStockThreshold: 0);

        Result result = item.Reserve(Quantity.CreatePositive(2).Value, clock);

        Assert.True(result.IsFailure);
        Assert.Equal(StockErrors.InsufficientStock, result.Error);
        Assert.Equal(1, item.OnHand.Value);
        Assert.Equal(0, item.Reserved.Value);
        Assert.Equal(1, item.Available.Value);
        Assert.Empty(item.DomainEvents);
    }

    [Fact]
    public void Create_WithValidInputsAndPositiveInitialStock_InitializesStateAndAuditAdjustment()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = StronglyTypedId.NewGuid(clock);
        SkuId skuId = SkuId.From(StronglyTypedId.NewGuid(clock));
        WarehouseId warehouseId = WarehouseId.New(clock);

        Result<StockItem> result = StockItem.Create(
            storeId,
            skuId,
            warehouseId,
            "  SKU-100  ",
            Quantity.Create(10).Value,
            lowStockThreshold: 3,
            clock);

        Assert.True(result.IsSuccess);
        StockItem item = result.Value;
        Assert.Equal(storeId, item.StoreId);
        Assert.Equal(skuId, item.SkuId);
        Assert.Equal(warehouseId, item.WarehouseId);
        Assert.Equal("SKU-100", item.SkuCode);
        Assert.Equal(10, item.OnHand.Value);
        Assert.Equal(0, item.Reserved.Value);
        Assert.Equal(10, item.Available.Value);
        Assert.Equal(3, item.LowStockThreshold);
        Assert.True(item.IsActive);
        Assert.Equal(BaseTime, item.CreatedAt);
        Assert.Equal(BaseTime, item.UpdatedAt);

        StockAdjustment adjustment = Assert.Single(item.Adjustments);
        Assert.Equal(item.Id, adjustment.StockItemId);
        Assert.Equal(10, adjustment.Delta);
        Assert.Equal(0, adjustment.OnHandBefore);
        Assert.Equal(10, adjustment.OnHandAfter);
        Assert.Equal(AdjustmentReason.InitialStock, adjustment.Reason);
        Assert.Equal(BaseTime, adjustment.OccurredAt);
    }

    [Fact]
    public void Create_WithZeroInitialStock_RecordsNoInitialAdjustment()
    {
        FakeTimeProvider clock = new(BaseTime);
        StockItem item = CreateStockItem(clock, initialOnHand: 0, lowStockThreshold: 2);

        Assert.Equal(0, item.OnHand.Value);
        Assert.Equal(0, item.Available.Value);
        Assert.Empty(item.Adjustments);
    }

    [Fact]
    public void Create_WithInvalidArguments_ReturnsExpectedValidationErrors()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = StronglyTypedId.NewGuid(clock);
        SkuId skuId = SkuId.From(StronglyTypedId.NewGuid(clock));
        WarehouseId warehouseId = WarehouseId.New(clock);

        Result<StockItem> emptyStore = StockItem.Create(Guid.Empty, skuId, warehouseId, "SKU-1", Quantity.Zero, 0, clock);
        Result<StockItem> blankSku = StockItem.Create(storeId, skuId, warehouseId, "   ", Quantity.Zero, 0, clock);
        Result<StockItem> longSku = StockItem.Create(storeId, skuId, warehouseId, new string('A', 65), Quantity.Zero, 0, clock);
        Result<StockItem> negativeThreshold = StockItem.Create(storeId, skuId, warehouseId, "SKU-1", Quantity.Zero, -1, clock);

        Assert.Equal(StockErrors.InvalidStoreId, emptyStore.Error);
        Assert.Equal(StockErrors.InvalidSkuCode, blankSku.Error);
        Assert.Equal(StockErrors.InvalidSkuCode, longSku.Error);
        Assert.Equal(StockErrors.InvalidThreshold, negativeThreshold.Error);
    }

    [Fact]
    public void Reserve_WhenCrossingLowStockThreshold_RaisesStockLowDomainEventOnce()
    {
        FakeTimeProvider clock = new(BaseTime);
        StockItem item = CreateStockItem(clock, initialOnHand: 5, lowStockThreshold: 2);
        clock.Advance(TimeSpan.FromMinutes(1));

        Result first = item.Reserve(Quantity.CreatePositive(3).Value, clock);

        Assert.True(first.IsSuccess);
        Assert.Equal(5, item.OnHand.Value);
        Assert.Equal(3, item.Reserved.Value);
        Assert.Equal(2, item.Available.Value);
        StockLowDomainEvent lowEvent = Assert.Single(item.DomainEvents.OfType<StockLowDomainEvent>());
        Assert.Equal(item.Id, lowEvent.StockItemId);
        Assert.Equal(item.StoreId, lowEvent.StoreId);
        Assert.Equal(item.SkuId, lowEvent.SkuId);
        Assert.Equal(2, lowEvent.Available);
        Assert.Equal(2, lowEvent.Threshold);
        Assert.Equal(BaseTime.AddMinutes(1), lowEvent.OccurredAt);

        item.ClearDomainEvents();
        Result second = item.Reserve(Quantity.CreatePositive(1).Value, clock);

        Assert.True(second.IsSuccess);
        Assert.Equal(1, item.Available.Value);
        Assert.Empty(item.DomainEvents);
    }

    [Fact]
    public void Reserve_WhenInactiveOrZeroQuantity_FailsWithoutMutation()
    {
        FakeTimeProvider clock = new(BaseTime);
        StockItem item = CreateStockItem(clock, initialOnHand: 5, lowStockThreshold: 1);

        Result zeroResult = item.Reserve(Quantity.Zero, clock);
        Assert.Equal(StockErrors.InvalidQuantity, zeroResult.Error);

        item.Deactivate(clock);
        Assert.False(item.IsActive);

        Result inactiveResult = item.Reserve(Quantity.CreatePositive(1).Value, clock);
        Assert.Equal(StockErrors.StockItemInactive, inactiveResult.Error);

        item.Activate(clock);
        Assert.True(item.IsActive);
        Assert.True(item.Reserve(Quantity.CreatePositive(1).Value, clock).IsSuccess);
    }

    [Fact]
    public void CommitReservation_DecrementsOnHandAndReserved_AndRejectsInvalidQuantities()
    {
        FakeTimeProvider clock = new(BaseTime);
        StockItem item = CreateStockItem(clock, initialOnHand: 10, lowStockThreshold: 2);
        Assert.True(item.Reserve(Quantity.CreatePositive(4).Value, clock).IsSuccess);
        clock.Advance(TimeSpan.FromMinutes(2));

        Result zero = item.CommitReservation(Quantity.Zero, clock);
        Result tooMuch = item.CommitReservation(Quantity.CreatePositive(5).Value, clock);
        Result committed = item.CommitReservation(Quantity.CreatePositive(4).Value, clock);

        Assert.Equal(StockErrors.InvalidQuantity, zero.Error);
        Assert.Equal(StockErrors.InsufficientReservedStock, tooMuch.Error);
        Assert.True(committed.IsSuccess);
        Assert.Equal(6, item.OnHand.Value);
        Assert.Equal(0, item.Reserved.Value);
        Assert.Equal(6, item.Available.Value);
        Assert.Equal(BaseTime.AddMinutes(2), item.UpdatedAt);
    }

    [Fact]
    public void ReleaseReservation_DecrementsReservedAndRestoresAvailable_AndRejectsInvalidQuantities()
    {
        FakeTimeProvider clock = new(BaseTime);
        StockItem item = CreateStockItem(clock, initialOnHand: 5, lowStockThreshold: 1);
        Assert.True(item.Reserve(Quantity.CreatePositive(3).Value, clock).IsSuccess);
        clock.Advance(TimeSpan.FromMinutes(3));

        Result zero = item.ReleaseReservation(Quantity.Zero, clock);
        Result tooMuch = item.ReleaseReservation(Quantity.CreatePositive(4).Value, clock);
        Result released = item.ReleaseReservation(Quantity.CreatePositive(2).Value, clock);

        Assert.Equal(StockErrors.InvalidQuantity, zero.Error);
        Assert.Equal(StockErrors.InsufficientReservedStock, tooMuch.Error);
        Assert.True(released.IsSuccess);
        Assert.Equal(5, item.OnHand.Value);
        Assert.Equal(1, item.Reserved.Value);
        Assert.Equal(4, item.Available.Value);
        Assert.Equal(BaseTime.AddMinutes(3), item.UpdatedAt);
    }

    [Fact]
    public void Adjust_SupportsPositiveAndNegativeDeltas_AndPreventsNegativeAvailable()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid actorId = StronglyTypedId.NewGuid(clock);
        StockItem item = CreateStockItem(clock, initialOnHand: 5, lowStockThreshold: 2);
        Assert.True(item.Reserve(Quantity.CreatePositive(2).Value, clock).IsSuccess);
        item.ClearDomainEvents();

        Result<StockAdjustment> zero = item.Adjust(0, AdjustmentReason.ManualCorrection, null, actorId, clock);
        Assert.Equal(StockErrors.ZeroAdjustment, zero.Error);

        // Available is 3 (5 on hand - 2 reserved); -4 would make OnHand=1 < Reserved=2
        Result<StockAdjustment> tooLow = item.Adjust(-4, AdjustmentReason.ManualCorrection, "bad", actorId, clock);
        Assert.Equal(StockErrors.AdjustmentWouldMakeAvailableNegative, tooLow.Error);

        Result<StockAdjustment> overflow = item.Adjust(int.MaxValue, AdjustmentReason.Restock, null, actorId, clock);
        Assert.Equal(StockErrors.InvalidQuantity, overflow.Error);

        // Drop Available from 3 -> 1 (crosses LowStockThreshold=2)
        clock.Advance(TimeSpan.FromMinutes(1));
        Result<StockAdjustment> decreased = item.Adjust(-2, AdjustmentReason.Damaged, " broken box ", actorId, clock);
        Assert.True(decreased.IsSuccess);
        Assert.Equal(3, item.OnHand.Value);
        Assert.Equal(1, item.Available.Value);
        Assert.Equal("broken box", decreased.Value.Reference);
        Assert.Equal(actorId, decreased.Value.ActorUserId);
        Assert.Equal(2, item.DomainEvents.Count);
        StockAdjustedDomainEvent adjustedEvent = Assert.Single(item.DomainEvents.OfType<StockAdjustedDomainEvent>());
        Assert.Equal(-2, adjustedEvent.Delta);
        Assert.Equal(3, adjustedEvent.OnHandAfter);
        Assert.Equal(1, adjustedEvent.AvailableAfter);
        Assert.Single(item.DomainEvents.OfType<StockLowDomainEvent>());

        item.ClearDomainEvents();
        Result<StockAdjustment> restocked = item.Restock(Quantity.CreatePositive(4).Value, "RMA-99", actorId, clock);
        Assert.True(restocked.IsSuccess);
        Assert.Equal(7, item.OnHand.Value);
        Assert.Equal(5, item.Available.Value);
        Assert.Equal(AdjustmentReason.ReturnedGood, restocked.Value.Reason);
        Assert.Single(item.DomainEvents.OfType<StockAdjustedDomainEvent>());

        Result<StockAdjustment> zeroRestock = item.Restock(Quantity.Zero, null, actorId, clock);
        Assert.Equal(StockErrors.InvalidQuantity, zeroRestock.Error);
    }

    [Fact]
    public void UpdateLowStockThreshold_ValidatesAndUpdatesThreshold()
    {
        FakeTimeProvider clock = new(BaseTime);
        StockItem item = CreateStockItem(clock, initialOnHand: 5, lowStockThreshold: 2);

        Assert.Equal(StockErrors.InvalidThreshold, item.UpdateLowStockThreshold(-1, clock).Error);
        Assert.True(item.UpdateLowStockThreshold(5, clock).IsSuccess);
        Assert.Equal(5, item.LowStockThreshold);
        Assert.Single(item.DomainEvents.OfType<StockLowDomainEvent>());
    }

    [Fact]
    public void Warehouse_Create_ValidatesAndInitializesProperties()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = StronglyTypedId.NewGuid(clock);

        Assert.Equal(StockErrors.InvalidStoreId, Warehouse.Create(Guid.Empty, "CAI-1", "Cairo Hub", true, clock).Error);
        Assert.Equal(StockErrors.InvalidWarehouse, Warehouse.Create(storeId, " ", "Cairo Hub", true, clock).Error);
        Assert.Equal(StockErrors.InvalidWarehouse, Warehouse.Create(storeId, "CAI-1", " ", true, clock).Error);

        Result<Warehouse> created = Warehouse.Create(storeId, " cai-1 ", " Cairo Hub ", true, clock);
        Assert.True(created.IsSuccess);
        Assert.Equal(storeId, created.Value.StoreId);
        Assert.Equal("CAI-1", created.Value.Code);
        Assert.Equal("Cairo Hub", created.Value.Name);
        Assert.True(created.Value.IsDefault);
        Assert.True(created.Value.IsActive);
        Assert.Equal(BaseTime, created.Value.CreatedAt);
    }

    [Fact]
    public void StronglyTypedIds_RejectEmptyGuid_AndRoundTripValues()
    {
        FakeTimeProvider clock = new(BaseTime);
        StockItemId stockItemId = StockItemId.New(clock);
        WarehouseId warehouseId = WarehouseId.New(clock);
        StockAdjustmentId adjustmentId = StockAdjustmentId.New(clock);
        Guid rawSku = StronglyTypedId.NewGuid(clock);
        SkuId skuId = SkuId.From(rawSku);

        Assert.Equal(stockItemId, StockItemId.From(stockItemId.Value));
        Assert.Equal(warehouseId, WarehouseId.From(warehouseId.Value));
        Assert.Equal(adjustmentId, StockAdjustmentId.From(adjustmentId.Value));
        Assert.Equal(rawSku, skuId.Value);

        Assert.Throws<ArgumentException>(() => StockItemId.From(Guid.Empty));
        Assert.Throws<ArgumentException>(() => WarehouseId.From(Guid.Empty));
        Assert.Throws<ArgumentException>(() => StockAdjustmentId.From(Guid.Empty));
        Assert.Throws<ArgumentException>(() => SkuId.From(Guid.Empty));
    }

    private static StockItem CreateStockItem(FakeTimeProvider clock, int initialOnHand, int lowStockThreshold)
    {
        Result<StockItem> result = StockItem.Create(
            StronglyTypedId.NewGuid(clock),
            SkuId.From(StronglyTypedId.NewGuid(clock)),
            WarehouseId.New(clock),
            "SKU-TEST",
            Quantity.Create(initialOnHand).Value,
            lowStockThreshold,
            clock);

        Assert.True(result.IsSuccess);
        return result.Value;
    }
}
