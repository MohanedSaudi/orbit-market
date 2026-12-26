using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Reviews.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Application.IntegrationEventHandlers;
using Orbit.Modules.Vendors.Application.Tests.TestDoubles;
using Orbit.Modules.Vendors.Application.Tiers;
using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Application.Tests.Tiers;

public sealed class VendorMetricConsumersTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 2, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Consumers_RecordAllFiveMetricTypes_AndCompute90DayRollingMetricsWithoutDoubleCounting()
    {
        InMemoryStoreRepository stores = new();
        InMemoryVendorMetricsRepository metricsRepo = new();
        InMemoryVendorMetricEventStore store = new(stores, metricsRepo);
        StoreId storeId = StoreId.New(new FakeTimeProvider(Now));

        OnOrderCompletedHandler orderHandler = new(store, NullLogger<OnOrderCompletedHandler>.Instance);
        OnLineCancelledHandler cancelHandler = new(store, NullLogger<OnLineCancelledHandler>.Instance);
        OnReturnCompletedHandler returnHandler = new(store, NullLogger<OnReturnCompletedHandler>.Instance);
        OnItemMarkedDamagedHandler damagedHandler = new(store, NullLogger<OnItemMarkedDamagedHandler>.Instance);
        OnReviewPublishedHandler reviewHandler = new(store, NullLogger<OnReviewPublishedHandler>.Instance);

        Guid dupOrderEventId = Guid.NewGuid();
        OrderCompletedIntegrationEvent order1 = new(dupOrderEventId, Now.AddDays(-10), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), storeId.Value, 10_000, "EGP");
        await orderHandler.HandleAsync(CreateContext(order1, OrderingEventTypes.OrderCompleted), CancellationToken.None);
        // Redelivery with same EventId must be idempotent.
        await orderHandler.HandleAsync(CreateContext(order1, OrderingEventTypes.OrderCompleted), CancellationToken.None);

        // Older than 90 days must be excluded from rolling window.
        OrderCompletedIntegrationEvent staleOrder = new(Guid.NewGuid(), Now.AddDays(-95), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), storeId.Value, 10_000, "EGP");
        await orderHandler.HandleAsync(CreateContext(staleOrder, OrderingEventTypes.OrderCompleted), CancellationToken.None);

        OrderCompletedIntegrationEvent order2 = new(Guid.NewGuid(), Now.AddDays(-2), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), storeId.Value, 15_000, "EGP");
        await orderHandler.HandleAsync(CreateContext(order2, OrderingEventTypes.OrderCompleted), CancellationToken.None);

        LineCancelledIntegrationEvent cancel1 = new(Guid.NewGuid(), Now.AddDays(-5), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), storeId.Value, Guid.NewGuid(), 1, 5_000, "EGP", "Out of stock");
        await cancelHandler.HandleAsync(CreateContext(cancel1, OrderingEventTypes.LineCancelled), CancellationToken.None);

        // Both ReturnCompleted and ItemMarkedDamaged on the same SubOrderId must count once in FaultyReturns.
        Guid sharedFaultySubOrderId = Guid.NewGuid();
        ReturnCompletedIntegrationEvent ret1 = new(Guid.NewGuid(), Now.AddDays(-4), Guid.NewGuid(), sharedFaultySubOrderId, Guid.NewGuid(), Guid.NewGuid(), storeId.Value, "Damaged", 5_000, "EGP", null);
        ItemMarkedDamagedIntegrationEvent dmg1 = new(Guid.NewGuid(), Now.AddDays(-4), Guid.NewGuid(), Guid.NewGuid(), sharedFaultySubOrderId, Guid.NewGuid(), storeId.Value, Guid.NewGuid(), Guid.NewGuid(), 1, "Broken screen");
        ItemMarkedDamagedIntegrationEvent dmg2 = new(Guid.NewGuid(), Now.AddDays(-3), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), storeId.Value, Guid.NewGuid(), Guid.NewGuid(), 1, "Cracked");
        await returnHandler.HandleAsync(CreateContext(ret1, OrderingEventTypes.ReturnCompleted), CancellationToken.None);
        await damagedHandler.HandleAsync(CreateContext(dmg1, InventoryEventTypes.ItemMarkedDamaged), CancellationToken.None);
        await damagedHandler.HandleAsync(CreateContext(dmg2, InventoryEventTypes.ItemMarkedDamaged), CancellationToken.None);

        ReviewPublishedIntegrationEvent rev1 = new(Guid.NewGuid(), Now.AddDays(-6), Guid.NewGuid(), Guid.NewGuid(), storeId.Value, 5);
        ReviewPublishedIntegrationEvent rev2 = new(Guid.NewGuid(), Now.AddDays(-1), Guid.NewGuid(), Guid.NewGuid(), storeId.Value, 4);
        await reviewHandler.HandleAsync(CreateContext(rev1, ReviewEventTypes.ReviewPublished), CancellationToken.None);
        await reviewHandler.HandleAsync(CreateContext(rev2, ReviewEventTypes.ReviewPublished), CancellationToken.None);

        IReadOnlyDictionary<StoreId, RollingMetricCounts> rolling = await store.GetRollingMetricsAsync(
            [storeId],
            Now.AddDays(-90),
            Now,
            CancellationToken.None);

        RollingMetricCounts counts = rolling[storeId];
        Assert.Equal(2, counts.CompletedOrders);
        Assert.Equal(1, counts.CancelledOrders);
        Assert.Equal(0, counts.LateShipments);
        Assert.Equal(2, counts.FaultyReturns);
        Assert.Equal(4.5m, counts.AverageRating);
    }

    [Fact]
    public async Task Consumers_InvalidPayloads_ThrowNonRetryableIntegrationEventException()
    {
        InMemoryStoreRepository stores = new();
        InMemoryVendorMetricsRepository metricsRepo = new();
        InMemoryVendorMetricEventStore store = new(stores, metricsRepo);

        OnOrderCompletedHandler orderHandler = new(store, NullLogger<OnOrderCompletedHandler>.Instance);
        OnReviewPublishedHandler reviewHandler = new(store, NullLogger<OnReviewPublishedHandler>.Instance);

        OrderCompletedIntegrationEvent emptyStore = new(Guid.NewGuid(), Now, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.Empty, 1000, "EGP");
        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(() =>
            orderHandler.HandleAsync(CreateContext(emptyStore, OrderingEventTypes.OrderCompleted), CancellationToken.None));

        ReviewPublishedIntegrationEvent badRating = new(Guid.NewGuid(), Now, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 6);
        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(() =>
            reviewHandler.HandleAsync(CreateContext(badRating, ReviewEventTypes.ReviewPublished), CancellationToken.None));
    }

    private static ConsumeContext<T> CreateContext<T>(T message, string eventType) where T : class =>
        new(
            Message: message,
            EventId: Guid.NewGuid(),
            EventType: eventType,
            Version: 1,
            OccurredAt: Now,
            AggregateId: Guid.NewGuid().ToString("D"),
            AggregateVersion: 1,
            CorrelationId: null,
            CausationId: null,
            TraceParent: null,
            Attempt: 1,
            RetryCount: 0);
}
