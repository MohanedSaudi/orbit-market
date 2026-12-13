using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Application.IntegrationEventHandlers;
using Orbit.Modules.Inventory.Domain.Reservations;
using Orbit.Modules.Inventory.Domain.Reservations.Events;
using Orbit.Modules.Inventory.Domain.StockItems;
using Orbit.Modules.Inventory.Domain.StockItems.Events;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;

namespace Orbit.Modules.Inventory.Application.Tests.IntegrationEventHandlers;

public sealed class OnLineCancelledHandlerTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task HandleAsync_WhenActiveThreeLineReservation_ReleasesOnlyCancelledLineAndKeepsOtherTwoActive()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        FakeReservationRepository reservationRepo = new();
        FakeStockItemRepository stockRepo = new();
        FakeAtomicStockUpdater atomicUpdater = new();

        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid orderGroupId = Guid.CreateVersion7(BaseTime);
        Guid buyerId = Guid.CreateVersion7(BaseTime);

        StockItem item1 = CreateStockItem(storeId, "SKU-1", initialOnHand: 10, clock);
        StockItem item2 = CreateStockItem(storeId, "SKU-2", initialOnHand: 10, clock);
        StockItem item3 = CreateStockItem(storeId, "SKU-3", initialOnHand: 10, clock);
        stockRepo.AddRange([item1, item2, item3]);

        Reservation reservation = Reservation.Create(
            orderGroupId,
            buyerId,
            [
                (item1.Id, item1.SkuId, Quantity.CreatePositive(2).Value),
                (item2.Id, item2.SkuId, Quantity.CreatePositive(3).Value),
                (item3.Id, item3.SkuId, Quantity.CreatePositive(1).Value),
            ],
            clock).Value;
        reservationRepo.Add(reservation);

        OnLineCancelledHandler handler = new(
            reservationRepo,
            stockRepo,
            atomicUpdater,
            clock,
            NullLogger<OnLineCancelledHandler>.Instance);

        await handler.HandleAsync(CreateContext(CreateEvent(orderGroupId, storeId, item2.SkuId.Value, quantity: 3)), ct);

        Assert.Equal(ReservationStatus.Active, reservation.Status);
        Assert.Equal(2, reservation.Lines.Count);
        Assert.DoesNotContain(reservation.Lines, l => l.SkuId == item2.SkuId);

        IReadOnlyCollection<AtomicStockItemLine> released = Assert.Single(atomicUpdater.ReleaseCalls);
        AtomicStockItemLine releasedLine = Assert.Single(released);
        Assert.Equal(item2.Id, releasedLine.StockItemId);
        Assert.Equal(3, releasedLine.Quantity.Value);
    }

    [Fact]
    public async Task HandleAsync_WhenCommittedThreeLineReservation_RestocksOnlyCancelledLineAndPreventsDoubleRestockOnLaterOrderCancel()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        FakeReservationRepository reservationRepo = new();
        FakeStockItemRepository stockRepo = new();
        FakeAtomicStockUpdater atomicUpdater = new();

        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid orderGroupId = Guid.CreateVersion7(BaseTime);
        Guid buyerId = Guid.CreateVersion7(BaseTime);
        Guid subOrderId = Guid.CreateVersion7(BaseTime);

        StockItem item1 = CreateStockItem(storeId, "SKU-1", initialOnHand: 8, clock);
        StockItem item2 = CreateStockItem(storeId, "SKU-2", initialOnHand: 7, clock);
        StockItem item3 = CreateStockItem(storeId, "SKU-3", initialOnHand: 9, clock);
        stockRepo.AddRange([item1, item2, item3]);

        Reservation reservation = Reservation.Create(
            orderGroupId,
            buyerId,
            [
                (item1.Id, item1.SkuId, Quantity.CreatePositive(2).Value),
                (item2.Id, item2.SkuId, Quantity.CreatePositive(3).Value),
                (item3.Id, item3.SkuId, Quantity.CreatePositive(1).Value),
            ],
            clock).Value;
        Assert.True(reservation.Commit(clock).IsSuccess);
        reservationRepo.Add(reservation);

        OnLineCancelledHandler lineHandler = new(
            reservationRepo,
            stockRepo,
            atomicUpdater,
            clock,
            NullLogger<OnLineCancelledHandler>.Instance);

        await lineHandler.HandleAsync(
            CreateContext(CreateEvent(orderGroupId, storeId, item2.SkuId.Value, quantity: 3, subOrderId: subOrderId)),
            ct);

        Assert.Equal(8, item1.OnHand.Value);
        Assert.Equal(10, item2.OnHand.Value);
        Assert.Equal(9, item3.OnHand.Value);
        Assert.Contains(item2.DomainEvents, e => e is StockAdjustedDomainEvent adj && adj.Delta == 3 && adj.Reason == AdjustmentReason.Restock);
        Assert.DoesNotContain(item1.DomainEvents, e => e is StockAdjustedDomainEvent);
        Assert.DoesNotContain(item3.DomainEvents, e => e is StockAdjustedDomainEvent);
        Assert.Equal(2, reservation.Lines.Count);

        // If the remaining SubOrder is later cancelled, item2 must NOT be restocked a second time
        OnOrderCancelledHandler orderHandler = new(
            reservationRepo,
            stockRepo,
            atomicUpdater,
            clock,
            NullLogger<OnOrderCancelledHandler>.Instance);

        OrderCancelledIntegrationEvent orderCancelled = new(
            Guid.CreateVersion7(BaseTime),
            BaseTime,
            subOrderId,
            orderGroupId,
            buyerId,
            storeId,
            20_000,
            "EGP",
            "Remaining cancelled");
        await orderHandler.HandleAsync(CreateOrderContext(orderCancelled), ct);

        Assert.Equal(10, item1.OnHand.Value);
        Assert.Equal(10, item2.OnHand.Value); // Still 10 (not 13!)
        Assert.Equal(10, item3.OnHand.Value);
        Assert.Empty(reservation.Lines);
    }

    [Fact]
    public async Task HandleAsync_WhenLastActiveLineCancelled_ReleasesWholeReservation()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        FakeReservationRepository reservationRepo = new();
        FakeStockItemRepository stockRepo = new();
        FakeAtomicStockUpdater atomicUpdater = new();

        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid orderGroupId = Guid.CreateVersion7(BaseTime);
        Guid buyerId = Guid.CreateVersion7(BaseTime);

        StockItem item = CreateStockItem(storeId, "SKU-LAST", initialOnHand: 5, clock);
        stockRepo.Add(item);
        Reservation reservation = Reservation.Create(
            orderGroupId,
            buyerId,
            [(item.Id, item.SkuId, Quantity.CreatePositive(2).Value)],
            clock).Value;
        reservationRepo.Add(reservation);

        OnLineCancelledHandler handler = new(
            reservationRepo,
            stockRepo,
            atomicUpdater,
            clock,
            NullLogger<OnLineCancelledHandler>.Instance);

        await handler.HandleAsync(CreateContext(CreateEvent(orderGroupId, storeId, item.SkuId.Value, quantity: 2)), ct);

        Assert.Equal(ReservationStatus.Released, reservation.Status);
        Assert.Contains(reservation.DomainEvents, e => e is ReservationReleasedDomainEvent);
    }

    [Fact]
    public async Task HandleAsync_WhenMissingLineOrInvalidPayload_HandlesNoOpOrThrowsNonRetryable()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        FakeReservationRepository reservationRepo = new();
        FakeStockItemRepository stockRepo = new();
        FakeAtomicStockUpdater atomicUpdater = new();

        OnLineCancelledHandler handler = new(
            reservationRepo,
            stockRepo,
            atomicUpdater,
            clock,
            NullLogger<OnLineCancelledHandler>.Instance);

        // Invalid IDs / zero quantity -> NonRetryable
        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(() =>
            handler.HandleAsync(CreateContext(CreateEvent(Guid.Empty, Guid.Empty, Guid.Empty, quantity: 0)), ct));

        // Missing reservation -> idempotent no-op
        await handler.HandleAsync(
            CreateContext(CreateEvent(Guid.CreateVersion7(BaseTime), Guid.CreateVersion7(BaseTime), Guid.CreateVersion7(BaseTime), quantity: 1)),
            ct);
        Assert.Empty(atomicUpdater.ReleaseCalls);
    }

    private static StockItem CreateStockItem(Guid storeId, string skuCode, int initialOnHand, TimeProvider clock) =>
        StockItem.Create(
            storeId,
            SkuId.From(Guid.CreateVersion7()),
            WarehouseId.New(clock),
            skuCode,
            Quantity.Create(initialOnHand).Value,
            lowStockThreshold: 1,
            clock).Value;

    private static LineCancelledIntegrationEvent CreateEvent(
        Guid orderGroupId,
        Guid storeId,
        Guid skuId,
        int quantity,
        Guid? subOrderId = null) =>
        new(
            EventId: Guid.CreateVersion7(BaseTime),
            OccurredAt: BaseTime,
            SubOrderId: subOrderId ?? Guid.CreateVersion7(BaseTime),
            OrderGroupId: orderGroupId,
            OrderLineId: Guid.CreateVersion7(BaseTime),
            StoreId: storeId,
            SkuId: skuId,
            Quantity: quantity,
            LineNetMinorUnits: 10_000,
            CurrencyCode: "EGP",
            Reason: "Stock-out");

    private static ConsumeContext<LineCancelledIntegrationEvent> CreateContext(LineCancelledIntegrationEvent message) =>
        new(
            Message: message,
            EventId: message.EventId,
            EventType: OrderingEventTypes.LineCancelled,
            Version: 1,
            OccurredAt: message.OccurredAt,
            AggregateId: message.SubOrderId.ToString("D"),
            AggregateVersion: 1,
            CorrelationId: null,
            CausationId: null,
            TraceParent: null,
            Attempt: 1,
            RetryCount: 0);

    private static ConsumeContext<OrderCancelledIntegrationEvent> CreateOrderContext(OrderCancelledIntegrationEvent message) =>
        new(
            Message: message,
            EventId: message.EventId,
            EventType: OrderingEventTypes.OrderCancelled,
            Version: 1,
            OccurredAt: message.OccurredAt,
            AggregateId: message.SubOrderId.ToString("D"),
            AggregateVersion: 2,
            CorrelationId: null,
            CausationId: null,
            TraceParent: null,
            Attempt: 1,
            RetryCount: 0);
}
