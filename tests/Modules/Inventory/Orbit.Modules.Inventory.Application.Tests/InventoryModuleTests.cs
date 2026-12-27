using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Application.Reservations.ExpireReservations;
using Orbit.Modules.Inventory.Contracts;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Domain.FlashSales;
using Orbit.Modules.Inventory.Domain.Reservations;
using Orbit.Modules.Inventory.Domain.Reservations.Events;
using Orbit.Modules.Inventory.Domain.Returns;
using Orbit.Modules.Inventory.Domain.StockItems;
using Orbit.Modules.Inventory.Domain.StockItems.Events;
using Orbit.Modules.Inventory.Infrastructure;
using Orbit.Modules.Inventory.Infrastructure.Jobs;
using Orbit.Modules.Inventory.Infrastructure.Messaging;
using Orbit.Modules.Inventory.Infrastructure.Persistence;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;

namespace Orbit.Modules.Inventory.Application.Tests;

public sealed class InventoryModuleTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void RegisterInventoryIntegrationEvents_RegistersAllPublishedAndConsumedEvents()
    {
        IntegrationEventTypeRegistry registry = new();
        registry.RegisterInventoryIntegrationEvents();

        Assert.True(registry.TryResolve(InventoryEventTypes.StockAdjusted, 1, out _));
        Assert.True(registry.TryResolve(InventoryEventTypes.StockReserved, 1, out _));
        Assert.True(registry.TryResolve(InventoryEventTypes.StockReservationFailed, 1, out _));
        Assert.True(registry.TryResolve(InventoryEventTypes.ReservationCommitted, 1, out _));
        Assert.True(registry.TryResolve(InventoryEventTypes.ReservationReleased, 1, out _));
        Assert.True(registry.TryResolve(InventoryEventTypes.ReservationExpired, 1, out _));
        Assert.True(registry.TryResolve(InventoryEventTypes.StockLow, 1, out _));
        Assert.True(registry.TryResolve(CatalogEventTypes.ProductPublished, 1, out _));
        Assert.True(registry.TryResolve(OrderingEventTypes.OrderGroupPlaced, 1, out _));
        Assert.True(registry.TryResolve(OrderingEventTypes.OrderCancelled, 1, out _));
        Assert.True(registry.TryResolve(OrderingEventTypes.LineCancelled, 1, out _));
    }

    [Fact]
    public void InventoryOutboxEventMapper_MapsAllDomainEventsToStableContractsNames()
    {
        FakeTimeProvider clock = new(BaseTime);
        InventoryOutboxEventMapper mapper = new();
        StockItemId stockId = StockItemId.New(clock);
        SkuId skuId = SkuId.From(Guid.CreateVersion7(BaseTime));
        ReservationId reservationId = ReservationId.New(clock);
        Guid orderGroupId = Guid.CreateVersion7(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);

        OutboxEventDescriptor? adjusted = mapper.Map(
            new StockAdjustedDomainEvent(stockId, storeId, skuId, 5, 10, 10, AdjustmentReason.Restock, clock));
        OutboxEventDescriptor? low = mapper.Map(
            new StockLowDomainEvent(stockId, storeId, skuId, 1, 2, clock));
        OutboxEventDescriptor? reserved = mapper.Map(
            new StockReservedDomainEvent(reservationId, orderGroupId, BaseTime.AddMinutes(10), [new(stockId, skuId, 1)], clock));
        OutboxEventDescriptor? failed = mapper.Map(
            new StockReservationFailedDomainEvent(orderGroupId, skuId, 3, 1, StockErrors.InsufficientStock.Code, clock));
        OutboxEventDescriptor? committed = mapper.Map(
            new ReservationCommittedDomainEvent(reservationId, orderGroupId, clock));
        OutboxEventDescriptor? released = mapper.Map(
            new ReservationReleasedDomainEvent(reservationId, orderGroupId, "Cancel", clock));
        OutboxEventDescriptor? expired = mapper.Map(
            new ReservationExpiredDomainEvent(reservationId, orderGroupId, clock));

        Assert.Equal(InventoryEventTypes.StockAdjusted, adjusted?.EventType);
        Assert.Equal(InventoryEventTypes.StockLow, low?.EventType);
        Assert.Equal(InventoryEventTypes.StockReserved, reserved?.EventType);
        Assert.Equal(InventoryEventTypes.StockReservationFailed, failed?.EventType);
        Assert.Equal(InventoryEventTypes.ReservationCommitted, committed?.EventType);
        Assert.Equal(InventoryEventTypes.ReservationReleased, released?.EventType);
        Assert.Equal(InventoryEventTypes.ReservationExpired, expired?.EventType);
    }

    [Fact]
    public void AddInventoryModule_RegistersPublicApiAndCatalogConsumer()
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddInventoryModule("Host=localhost;Database=orbit;Username=orbit;Password=orbit");

        Assert.Contains(services, static d => d.ServiceType == typeof(IInventoryApi));
        Assert.Contains(services, static d => d.ServiceType == typeof(IIntegrationEventHandler<ProductPublishedIntegrationEvent>));
        Assert.Contains(services, static d => d.ServiceType == typeof(IIntegrationEventHandler<OrderGroupPlacedIntegrationEvent>));
        Assert.Contains(services, static d => d.ServiceType == typeof(IIntegrationEventHandler<OrderCancelledIntegrationEvent>));
        Assert.Contains(services, static d => d.ServiceType == typeof(IIntegrationEventHandler<LineCancelledIntegrationEvent>));
        Assert.Contains(services, static d => d.ServiceType == typeof(IExpiredReservationBatchClaimer));
        Assert.Contains(services, static d => d.ServiceType == typeof(ExpireReservationsJob));
        Assert.Contains(services, static d => d.ServiceType == typeof(IBucketAllocator));
        Assert.Contains(services, static d => d.ServiceType == typeof(IFlashSaleRuleRepository));
        Assert.Contains(services, static d => d.ServiceType == typeof(IFlashSaleReadRepository));
        Assert.Contains(services, static d => d.ServiceType == typeof(IReturnInspectionRepository));
        Assert.Contains(services, static d => d.ServiceType == typeof(IDamagedStockReadRepository));
        Assert.Contains(services, static d => d.ServiceType == typeof(IIntegrationEventHandler<ReturnReceivedIntegrationEvent>));
    }

    [Fact]
    public void InventoryDbContext_HasNoPendingModelChanges()
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddInventoryModule("Host=localhost;Database=orbit;Username=orbit;Password=orbit");

        using ServiceProvider sp = services.BuildServiceProvider();
        using IServiceScope scope = sp.CreateScope();
        InventoryDbContext dbContext = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();

        Assert.False(dbContext.Database.HasPendingModelChanges());
    }
}
