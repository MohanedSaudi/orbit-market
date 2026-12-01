using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Application.StockItems.AdjustStock;
using Orbit.Modules.Inventory.Application.StockItems.DomainEventHandlers;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Domain.StockItems;
using Orbit.Modules.Inventory.Domain.StockItems.Events;

namespace Orbit.Modules.Inventory.Application.Tests.StockItems;

public sealed class AdjustStockHandlerTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task AdjustStock_WhenStoreMemberAdjusts_UpdatesStockAndRaisesEvents()
    {
        FakeTimeProvider clock = new(BaseTime);
        FakeStockItemRepository repo = new();
        FakeVendorsApi vendorsApi = new();
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid actorId = Guid.CreateVersion7(BaseTime);
        vendorsApi.Memberships.Add((storeId, actorId));

        StockItem item = StockItem.Create(
            storeId,
            SkuId.From(Guid.CreateVersion7(BaseTime)),
            WarehouseId.New(clock),
            "SKU-100",
            Quantity.Create(5).Value,
            lowStockThreshold: 2,
            clock).Value;
        repo.Add(item);

        AdjustStockCommandHandler handler = new(
            repo,
            vendorsApi,
            clock,
            NullLogger<AdjustStockCommandHandler>.Instance);

        Result<StockItemDto> result = await handler.HandleAsync(
            new AdjustStockCommand(item.Id.Value, actorId, IsAdmin: false, Delta: -3, Reason: "CycleCount", Reference: "COUNT-1"),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(2, result.Value.OnHand);
        Assert.Equal(2, result.Value.Available);
        Assert.Single(item.DomainEvents.OfType<StockAdjustedDomainEvent>());
        Assert.Single(item.DomainEvents.OfType<StockLowDomainEvent>());
    }

    [Fact]
    public async Task AdjustStock_WhenCallerNotStoreMember_ReturnsForbidden_AndAdminBypasses()
    {
        FakeTimeProvider clock = new(BaseTime);
        FakeStockItemRepository repo = new();
        FakeVendorsApi vendorsApi = new();
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid outsiderId = Guid.CreateVersion7(BaseTime);

        StockItem item = StockItem.Create(
            storeId,
            SkuId.From(Guid.CreateVersion7(BaseTime)),
            WarehouseId.New(clock),
            "SKU-200",
            Quantity.Create(5).Value,
            lowStockThreshold: 1,
            clock).Value;
        repo.Add(item);

        AdjustStockCommandHandler handler = new(
            repo,
            vendorsApi,
            clock,
            NullLogger<AdjustStockCommandHandler>.Instance);

        Result<StockItemDto> forbidden = await handler.HandleAsync(
            new AdjustStockCommand(item.Id.Value, outsiderId, IsAdmin: false, Delta: 5, Reason: "Restock", Reference: null),
            TestContext.Current.CancellationToken);

        Assert.True(forbidden.IsFailure);
        Assert.Equal(ErrorType.Forbidden, forbidden.Error.Type);

        Result<StockItemDto> adminResult = await handler.HandleAsync(
            new AdjustStockCommand(item.Id.Value, outsiderId, IsAdmin: true, Delta: 5, Reason: "Restock", Reference: "OPS-1"),
            TestContext.Current.CancellationToken);

        Assert.True(adminResult.IsSuccess);
        Assert.Equal(10, adminResult.Value.OnHand);
    }

    [Fact]
    public async Task AdjustStock_WhenReducingBelowReserved_ReturnsConflict()
    {
        FakeTimeProvider clock = new(BaseTime);
        FakeStockItemRepository repo = new();
        FakeVendorsApi vendorsApi = new();
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid actorId = Guid.CreateVersion7(BaseTime);
        vendorsApi.Memberships.Add((storeId, actorId));

        StockItem item = StockItem.Create(
            storeId,
            SkuId.From(Guid.CreateVersion7(BaseTime)),
            WarehouseId.New(clock),
            "SKU-300",
            Quantity.Create(5).Value,
            lowStockThreshold: 1,
            clock).Value;
        item.Reserve(Quantity.CreatePositive(4).Value, clock);
        repo.Add(item);

        AdjustStockCommandHandler handler = new(
            repo,
            vendorsApi,
            clock,
            NullLogger<AdjustStockCommandHandler>.Instance);

        Result<StockItemDto> result = await handler.HandleAsync(
            new AdjustStockCommand(item.Id.Value, actorId, IsAdmin: false, Delta: -2, Reason: "Damaged", Reference: null),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure);
        Assert.Equal(StockErrors.AdjustmentWouldMakeAvailableNegative, result.Error);
    }

    [Fact]
    public async Task StockDomainEventHandlers_EnqueueStableOutboxEvents()
    {
        FakeTimeProvider clock = new(BaseTime);
        FakeInventoryOutbox outbox = new();
        StockItemId itemId = StockItemId.New(clock);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        SkuId skuId = SkuId.From(Guid.CreateVersion7(BaseTime));

        await new StockAdjustedDomainEventHandler(outbox).HandleAsync(
            new DomainEventNotification<StockAdjustedDomainEvent>(
                new StockAdjustedDomainEvent(itemId, storeId, skuId, -2, 3, 2, AdjustmentReason.Damaged, clock)),
            TestContext.Current.CancellationToken);

        await new StockLowDomainEventHandler(outbox).HandleAsync(
            new DomainEventNotification<StockLowDomainEvent>(
                new StockLowDomainEvent(itemId, storeId, skuId, 2, 2, clock)),
            TestContext.Current.CancellationToken);

        Assert.Equal(
            [InventoryEventTypes.StockAdjusted, InventoryEventTypes.StockLow],
            outbox.Messages.Select(static m => m.EventType).ToArray());
    }
}
