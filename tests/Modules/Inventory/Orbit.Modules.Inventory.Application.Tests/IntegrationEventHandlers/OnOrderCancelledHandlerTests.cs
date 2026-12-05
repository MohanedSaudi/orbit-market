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

public sealed class OnOrderCancelledHandlerTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 4, 11, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task HandleAsync_WhenActiveSingleStoreReservation_ReleasesReservationAndStock()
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

        StockItem item = CreateStockItem(storeId, "SKU-1", initialOnHand: 10, clock);
        stockRepo.Add(item);

        Reservation reservation = Reservation.Create(
            orderGroupId,
            buyerId,
            [(item.Id, item.SkuId, Quantity.CreatePositive(3).Value)],
            clock).Value;
        reservationRepo.Add(reservation);

        OnOrderCancelledHandler handler = new(
            reservationRepo,
            stockRepo,
            atomicUpdater,
            clock,
            NullLogger<OnOrderCancelledHandler>.Instance);

        await handler.HandleAsync(CreateContext(CreateEvent(subOrderId, orderGroupId, buyerId, storeId)), ct);

        Assert.Equal(ReservationStatus.Released, reservation.Status);
        Assert.Contains(reservation.DomainEvents, e => e is ReservationReleasedDomainEvent);
        IReadOnlyCollection<AtomicStockItemLine> released = Assert.Single(atomicUpdater.ReleaseCalls);
        AtomicStockItemLine line = Assert.Single(released);
        Assert.Equal(item.Id, line.StockItemId);
        Assert.Equal(3, line.Quantity.Value);
    }

    [Fact]
    public async Task HandleAsync_WhenActiveMultiStoreReservation_ReleasesOnlyCancelledStoreLines()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        FakeReservationRepository reservationRepo = new();
        FakeStockItemRepository stockRepo = new();
        FakeAtomicStockUpdater atomicUpdater = new();

        Guid storeA = Guid.CreateVersion7(BaseTime);
        Guid storeB = Guid.CreateVersion7(BaseTime);
        Guid orderGroupId = Guid.CreateVersion7(BaseTime);
        Guid buyerId = Guid.CreateVersion7(BaseTime);

        StockItem itemA = CreateStockItem(storeA, "SKU-A", initialOnHand: 10, clock);
        StockItem itemB = CreateStockItem(storeB, "SKU-B", initialOnHand: 10, clock);
        stockRepo.AddRange([itemA, itemB]);

        Reservation reservation = Reservation.Create(
            orderGroupId,
            buyerId,
            [
                (itemA.Id, itemA.SkuId, Quantity.CreatePositive(2).Value),
                (itemB.Id, itemB.SkuId, Quantity.CreatePositive(4).Value),
            ],
            clock).Value;
        reservationRepo.Add(reservation);

        OnOrderCancelledHandler handler = new(
            reservationRepo,
            stockRepo,
            atomicUpdater,
            clock,
            NullLogger<OnOrderCancelledHandler>.Instance);

        await handler.HandleAsync(CreateContext(CreateEvent(Guid.CreateVersion7(BaseTime), orderGroupId, buyerId, storeA)), ct);

        Assert.Equal(ReservationStatus.Active, reservation.Status);
        ReservationLine remaining = Assert.Single(reservation.Lines);
        Assert.Equal(itemB.Id, remaining.StockItemId);
        IReadOnlyCollection<AtomicStockItemLine> released = Assert.Single(atomicUpdater.ReleaseCalls);
        AtomicStockItemLine releasedLine = Assert.Single(released);
        Assert.Equal(itemA.Id, releasedLine.StockItemId);
        Assert.Equal(2, releasedLine.Quantity.Value);
    }

    [Fact]
    public async Task HandleAsync_WhenCommittedReservation_RestocksCancelledStoreItemsOnly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        FakeReservationRepository reservationRepo = new();
        FakeStockItemRepository stockRepo = new();
        FakeAtomicStockUpdater atomicUpdater = new();

        Guid storeA = Guid.CreateVersion7(BaseTime);
        Guid storeB = Guid.CreateVersion7(BaseTime);
        Guid orderGroupId = Guid.CreateVersion7(BaseTime);
        Guid buyerId = Guid.CreateVersion7(BaseTime);
        Guid subOrderId = Guid.CreateVersion7(BaseTime);

        StockItem itemA = CreateStockItem(storeA, "SKU-A", initialOnHand: 7, clock);
        StockItem itemB = CreateStockItem(storeB, "SKU-B", initialOnHand: 5, clock);
        stockRepo.AddRange([itemA, itemB]);

        Reservation reservation = Reservation.Create(
            orderGroupId,
            buyerId,
            [
                (itemA.Id, itemA.SkuId, Quantity.CreatePositive(3).Value),
                (itemB.Id, itemB.SkuId, Quantity.CreatePositive(2).Value),
            ],
            clock).Value;
        Assert.True(reservation.Commit(clock).IsSuccess);
        reservationRepo.Add(reservation);

        OnOrderCancelledHandler handler = new(
            reservationRepo,
            stockRepo,
            atomicUpdater,
            clock,
            NullLogger<OnOrderCancelledHandler>.Instance);

        await handler.HandleAsync(CreateContext(CreateEvent(subOrderId, orderGroupId, buyerId, storeA)), ct);

        Assert.Equal(10, itemA.OnHand.Value);
        Assert.Equal(5, itemB.OnHand.Value);
        Assert.Empty(atomicUpdater.ReleaseCalls);
        Assert.Contains(itemA.DomainEvents, e => e is StockAdjustedDomainEvent adj && adj.Delta == 3 && adj.Reason == AdjustmentReason.Restock);
        Assert.DoesNotContain(itemB.DomainEvents, e => e is StockAdjustedDomainEvent);
    }

    [Fact]
    public async Task HandleAsync_WhenReservationMissingOrAlreadyReleased_IsIdempotentNoOp()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        FakeReservationRepository reservationRepo = new();
        FakeStockItemRepository stockRepo = new();
        FakeAtomicStockUpdater atomicUpdater = new();

        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid orderGroupId = Guid.CreateVersion7(BaseTime);
        Guid buyerId = Guid.CreateVersion7(BaseTime);

        OnOrderCancelledHandler handler = new(
            reservationRepo,
            stockRepo,
            atomicUpdater,
            clock,
            NullLogger<OnOrderCancelledHandler>.Instance);

        // Missing reservation -> no-op
        await handler.HandleAsync(CreateContext(CreateEvent(Guid.CreateVersion7(BaseTime), orderGroupId, buyerId, storeId)), ct);
        Assert.Empty(atomicUpdater.ReleaseCalls);

        // Already released reservation -> no-op
        StockItem item = CreateStockItem(storeId, "SKU-R", initialOnHand: 10, clock);
        stockRepo.Add(item);
        Reservation released = Reservation.Create(
            orderGroupId,
            buyerId,
            [(item.Id, item.SkuId, Quantity.CreatePositive(1).Value)],
            clock).Value;
        Assert.True(released.Release("Already released", clock).IsSuccess);
        reservationRepo.Add(released);

        await handler.HandleAsync(CreateContext(CreateEvent(Guid.CreateVersion7(BaseTime), orderGroupId, buyerId, storeId)), ct);
        Assert.Empty(atomicUpdater.ReleaseCalls);
    }

    [Fact]
    public async Task HandleAsync_WhenInvalidIdsOrAtomicReleaseFails_ThrowsExpectedException()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        FakeReservationRepository reservationRepo = new();
        FakeStockItemRepository stockRepo = new();
        FakeAtomicStockUpdater atomicUpdater = new();

        OnOrderCancelledHandler handler = new(
            reservationRepo,
            stockRepo,
            atomicUpdater,
            clock,
            NullLogger<OnOrderCancelledHandler>.Instance);

        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(() =>
            handler.HandleAsync(CreateContext(CreateEvent(Guid.Empty, Guid.Empty, Guid.CreateVersion7(BaseTime), Guid.Empty)), ct));

        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid orderGroupId = Guid.CreateVersion7(BaseTime);
        Guid buyerId = Guid.CreateVersion7(BaseTime);
        StockItem item = CreateStockItem(storeId, "SKU-ERR", initialOnHand: 5, clock);
        stockRepo.Add(item);
        Reservation reservation = Reservation.Create(
            orderGroupId,
            buyerId,
            [(item.Id, item.SkuId, Quantity.CreatePositive(2).Value)],
            clock).Value;
        reservationRepo.Add(reservation);
        atomicUpdater.OnRelease = _ => StockErrors.InsufficientReservedStock;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            handler.HandleAsync(CreateContext(CreateEvent(Guid.CreateVersion7(BaseTime), orderGroupId, buyerId, storeId)), ct));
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

    private static OrderCancelledIntegrationEvent CreateEvent(
        Guid subOrderId,
        Guid orderGroupId,
        Guid buyerId,
        Guid storeId) =>
        new(
            EventId: Guid.CreateVersion7(BaseTime),
            OccurredAt: BaseTime,
            SubOrderId: subOrderId,
            OrderGroupId: orderGroupId,
            BuyerId: buyerId,
            StoreId: storeId,
            RefundableMinorUnits: 15_000,
            CurrencyCode: "EGP",
            Reason: "Buyer cancelled");

    private static ConsumeContext<OrderCancelledIntegrationEvent> CreateContext(OrderCancelledIntegrationEvent message) =>
        new(
            Message: message,
            EventId: message.EventId,
            EventType: OrderingEventTypes.OrderCancelled,
            Version: 1,
            OccurredAt: message.OccurredAt,
            AggregateId: message.SubOrderId.ToString("D"),
            AggregateVersion: 1,
            CorrelationId: null,
            CausationId: null,
            TraceParent: null,
            Attempt: 1,
            RetryCount: 0);
}
