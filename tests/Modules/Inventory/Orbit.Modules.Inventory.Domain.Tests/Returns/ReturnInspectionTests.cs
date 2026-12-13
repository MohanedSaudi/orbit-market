using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Domain.Returns;
using Orbit.Modules.Inventory.Domain.Returns.Events;
using Orbit.Modules.Inventory.Domain.StockItems;

using Xunit;

namespace Orbit.Modules.Inventory.Domain.Tests.Returns;

public sealed class ReturnInspectionTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero));

    [Fact]
    public void RecordReceivedCreatesPendingInspection()
    {
        Guid shipmentId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        DateTimeOffset receivedAt = _clock.GetUtcNow().AddMinutes(-5);

        Result<InspectionResult> result = InspectionResult.RecordReceived(
            shipmentId,
            subOrderId,
            storeId,
            receivedAt,
            _clock);

        Assert.True(result.IsSuccess);
        InspectionResult inspection = result.Value;
        Assert.Equal(shipmentId, inspection.ShipmentId);
        Assert.Equal(subOrderId, inspection.SubOrderId);
        Assert.Equal(storeId, inspection.StoreId);
        Assert.Equal(InspectionStatus.Pending, inspection.Status);
        Assert.Equal(receivedAt, inspection.ReceivedAt);
        Assert.Null(inspection.Condition);
        Assert.Null(inspection.InspectedAt);
        Assert.Empty(inspection.DomainEvents);
    }

    [Fact]
    public void RecordReceivedRejectsEmptyIds()
    {
        DateTimeOffset now = _clock.GetUtcNow();

        Assert.True(InspectionResult.RecordReceived(Guid.Empty, Guid.CreateVersion7(), Guid.CreateVersion7(), now, _clock).IsFailure);
        Assert.True(InspectionResult.RecordReceived(Guid.CreateVersion7(), Guid.Empty, Guid.CreateVersion7(), now, _clock).IsFailure);
        Assert.True(InspectionResult.RecordReceived(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.Empty, now, _clock).IsFailure);
    }

    [Fact]
    public void MarkRestockedTransitionsToRestockedAndRaisesItemRestockedEvent()
    {
        InspectionResult inspection = CreatePending();
        StockItemId stockItemId = StockItemId.New(_clock);
        SkuId skuId = SkuId.From(Guid.CreateVersion7());
        Guid actorUserId = Guid.CreateVersion7();

        Result result = inspection.MarkRestocked(
            stockItemId,
            skuId,
            Quantity.Create(2).Value,
            onHandAfter: 12,
            availableAfter: 10,
            notes: "Unopened packaging",
            actorUserId,
            _clock);

        Assert.True(result.IsSuccess);
        Assert.Equal(InspectionStatus.Restocked, inspection.Status);
        Assert.Equal(ItemCondition.Good, inspection.Condition);
        Assert.Equal(stockItemId, inspection.StockItemId);
        Assert.Equal(skuId, inspection.SkuId);
        Assert.Equal(2, inspection.Quantity?.Value);
        Assert.Equal("Unopened packaging", inspection.Notes);
        Assert.Equal(actorUserId, inspection.InspectedByUserId);
        Assert.Equal(_clock.GetUtcNow(), inspection.InspectedAt);

        ItemRestockedDomainEvent domainEvent = Assert.Single(
            inspection.DomainEvents.OfType<ItemRestockedDomainEvent>());
        Assert.Equal(inspection.Id, domainEvent.InspectionResultId);
        Assert.Equal(inspection.SubOrderId, domainEvent.SubOrderId);
        Assert.Equal(inspection.ShipmentId, domainEvent.ShipmentId);
        Assert.Equal(stockItemId, domainEvent.StockItemId);
        Assert.Equal(skuId, domainEvent.SkuId);
        Assert.Equal(2, domainEvent.Quantity);
        Assert.Equal(12, domainEvent.OnHandAfter);
        Assert.Equal(10, domainEvent.AvailableAfter);
    }

    [Fact]
    public void MarkDamagedTransitionsToMarkedDamagedCreatesDamagedEntryAndRaisesEvent()
    {
        InspectionResult inspection = CreatePending();
        StockItemId stockItemId = StockItemId.New(_clock);
        SkuId skuId = SkuId.From(Guid.CreateVersion7());
        WarehouseId warehouseId = WarehouseId.New(_clock);
        Guid actorUserId = Guid.CreateVersion7();

        Result<DamagedStockEntry> result = inspection.MarkDamaged(
            stockItemId,
            skuId,
            warehouseId,
            Quantity.Create(3).Value,
            notes: "Cracked screen",
            actorUserId,
            _clock);

        Assert.True(result.IsSuccess);
        Assert.Equal(InspectionStatus.MarkedDamaged, inspection.Status);
        Assert.Equal(ItemCondition.Damaged, inspection.Condition);
        Assert.Equal(stockItemId, inspection.StockItemId);
        Assert.Equal(skuId, inspection.SkuId);
        Assert.Equal(3, inspection.Quantity?.Value);

        DamagedStockEntry entry = result.Value;
        Assert.Equal(inspection.Id, entry.InspectionResultId);
        Assert.Equal(stockItemId, entry.StockItemId);
        Assert.Equal(inspection.StoreId, entry.StoreId);
        Assert.Equal(skuId, entry.SkuId);
        Assert.Equal(warehouseId, entry.WarehouseId);
        Assert.Equal(inspection.SubOrderId, entry.SubOrderId);
        Assert.Equal(inspection.ShipmentId, entry.ShipmentId);
        Assert.Equal(3, entry.Quantity.Value);
        Assert.Equal("Cracked screen", entry.Notes);
        Assert.Equal(actorUserId, entry.RecordedByUserId);

        ItemMarkedDamagedDomainEvent domainEvent = Assert.Single(
            inspection.DomainEvents.OfType<ItemMarkedDamagedDomainEvent>());
        Assert.Equal(inspection.Id, domainEvent.InspectionResultId);
        Assert.Equal(entry.Id, domainEvent.DamagedStockEntryId);
        Assert.Equal(3, domainEvent.Quantity);
        Assert.Equal("Cracked screen", domainEvent.Notes);
    }

    [Fact]
    public void SecondInspectionIsRejectedWithConflict()
    {
        InspectionResult inspection = CreatePending();
        StockItemId stockItemId = StockItemId.New(_clock);
        SkuId skuId = SkuId.From(Guid.CreateVersion7());
        WarehouseId warehouseId = WarehouseId.New(_clock);
        Guid actorUserId = Guid.CreateVersion7();

        Result first = inspection.MarkDamaged(
            stockItemId,
            skuId,
            warehouseId,
            Quantity.Create(1).Value,
            notes: "Water damage",
            actorUserId,
            _clock);
        Assert.True(first.IsSuccess);

        Result second = inspection.MarkRestocked(
            stockItemId,
            skuId,
            Quantity.Create(1).Value,
            onHandAfter: 1,
            availableAfter: 1,
            notes: "Try to restock damaged item",
            actorUserId,
            _clock);

        Assert.True(second.IsFailure);
        Assert.Equal(ReturnErrors.AlreadyInspected.Code, second.Error.Code);
        Assert.Equal(ErrorType.Conflict, second.Error.Type);
    }

    [Fact]
    public void MarkRestockedAndMarkDamagedRejectZeroQuantityAndLongNotes()
    {
        InspectionResult inspection = CreatePending();
        StockItemId stockItemId = StockItemId.New(_clock);
        SkuId skuId = SkuId.From(Guid.CreateVersion7());
        WarehouseId warehouseId = WarehouseId.New(_clock);
        Guid actorUserId = Guid.CreateVersion7();
        string longNotes = new('a', InspectionResult.MaxNotesLength + 1);

        Assert.Equal(
            ReturnErrors.InvalidQuantity.Code,
            inspection.MarkRestocked(stockItemId, skuId, Quantity.Zero, 1, 1, null, actorUserId, _clock).Error.Code);
        Assert.Equal(
            ReturnErrors.NotesTooLong.Code,
            inspection.MarkDamaged(stockItemId, skuId, warehouseId, Quantity.Create(1).Value, longNotes, actorUserId, _clock).Error.Code);
    }

    private InspectionResult CreatePending() =>
        InspectionResult.RecordReceived(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            _clock.GetUtcNow(),
            _clock).Value;
}
