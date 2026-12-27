using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Application.IntegrationEventHandlers;
using Orbit.Modules.Inventory.Application.Reservations.ExpireReservations;
using Orbit.Modules.Inventory.Domain.Reservations;
using Orbit.Modules.Inventory.Domain.Reservations.Events;
using Orbit.Modules.Inventory.Domain.StockItems;
using Orbit.Modules.Inventory.Infrastructure.StockItems;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;

namespace Orbit.Modules.Inventory.Application.Tests.IntegrationEventHandlers;

public sealed class OnOrderGroupPlacedHandlerTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task HandleAsync_WhenActiveReservation_CommitsStockAndRemainsImmuneToExpiryAfter15Minutes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        FakeReservationRepository reservationRepo = new();
        SpyAtomicStockSqlSession sqlSession = new();
        AtomicStockUpdater atomicUpdater = new(sqlSession, clock, NullLogger<AtomicStockUpdater>.Instance);

        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid orderGroupId = Guid.CreateVersion7(BaseTime);
        Guid buyerId = Guid.CreateVersion7(BaseTime);
        StockItemId stockItemId = StockItemId.New(clock);
        SkuId skuId = SkuId.From(Guid.CreateVersion7(BaseTime));

        sqlSession.Seed(new SpyAtomicStockSqlSession.SimulatedRow
        {
            StockItemId = stockItemId.Value,
            StoreId = storeId,
            SkuId = skuId.Value,
            OnHand = 10,
            Reserved = 3,
            LowStockThreshold = 1,
        });

        Reservation reservation = Reservation.Create(
            orderGroupId,
            buyerId,
            [(stockItemId, skuId, Quantity.CreatePositive(3).Value)],
            clock).Value;
        reservation.ClearDomainEvents();
        reservationRepo.Add(reservation);

        OnOrderGroupPlacedHandler handler = new(
            reservationRepo,
            atomicUpdater,
            clock,
            NullLogger<OnOrderGroupPlacedHandler>.Instance);

        OrderGroupPlacedIntegrationEvent placed = CreateEvent(orderGroupId, buyerId, [reservation.Id.Value], BaseTime);
        await handler.HandleAsync(CreateContext(placed), ct);

        Assert.Equal(ReservationStatus.Committed, reservation.Status);
        Assert.Equal(BaseTime, reservation.CommittedAt);
        Assert.Single(reservation.DomainEvents.OfType<ReservationCommittedDomainEvent>());

        SpyAtomicStockSqlSession.SimulatedRow row = sqlSession.GetBySku(skuId.Value);
        Assert.Equal(7, row.OnHand);
        Assert.Equal(0, row.Reserved);

        // Advance 15 minutes (> 10m TTL) and run ExpireReservations -> 0 units expired, sellable stock stays 7.
        clock.Advance(TimeSpan.FromMinutes(15));
        ActiveOnlyBatchClaimer claimer = new(reservationRepo);
        ExpireReservationsCommandHandler expireHandler = new(
            claimer,
            atomicUpdater,
            clock,
            NullLogger<ExpireReservationsCommandHandler>.Instance);

        Result<ExpireReservationsResult> expireResult = await expireHandler.HandleAsync(
            new ExpireReservationsCommand(BatchSize: 50),
            ct);

        Assert.True(expireResult.IsSuccess);
        Assert.Equal(0, expireResult.Value.ExpiredCount);
        Assert.Equal(0, expireResult.Value.UnitsReleased);
        Assert.Equal(ReservationStatus.Committed, reservation.Status);
        Assert.Equal(7, row.OnHand);
        Assert.Equal(0, row.Reserved);
    }

    [Fact]
    public async Task HandleAsync_WhenDuplicateEventDelivered_IsIdempotentNoOp()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        FakeReservationRepository reservationRepo = new();
        FakeAtomicStockUpdater atomicUpdater = new();

        Guid orderGroupId = Guid.CreateVersion7(BaseTime);
        Guid buyerId = Guid.CreateVersion7(BaseTime);
        Reservation reservation = Reservation.Create(
            orderGroupId,
            buyerId,
            [(StockItemId.New(clock), SkuId.From(Guid.CreateVersion7(BaseTime)), Quantity.CreatePositive(2).Value)],
            clock).Value;
        reservationRepo.Add(reservation);

        OnOrderGroupPlacedHandler handler = new(
            reservationRepo,
            atomicUpdater,
            clock,
            NullLogger<OnOrderGroupPlacedHandler>.Instance);

        OrderGroupPlacedIntegrationEvent first = CreateEvent(orderGroupId, buyerId, [reservation.Id.Value], BaseTime);
        await handler.HandleAsync(CreateContext(first), ct);

        // Replay with new EventId for same OrderGroupId -> idempotent, zero extra commit calls.
        OrderGroupPlacedIntegrationEvent replay = first with { EventId = Guid.CreateVersion7(BaseTime) };
        await handler.HandleAsync(CreateContext(replay), ct);

        Assert.Equal(ReservationStatus.Committed, reservation.Status);
        Assert.Single(atomicUpdater.CommitCalls);
    }

    [Fact]
    public async Task HandleAsync_WhenReservationIdsEmptyOrBrokerLaggedPastTtl_CommitsGracefully()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        FakeReservationRepository reservationRepo = new();
        FakeAtomicStockUpdater atomicUpdater = new();

        Guid orderGroupId = Guid.CreateVersion7(BaseTime);
        Guid buyerId = Guid.CreateVersion7(BaseTime);
        Reservation reservation = Reservation.Create(
            orderGroupId,
            buyerId,
            [(StockItemId.New(clock), SkuId.From(Guid.CreateVersion7(BaseTime)), Quantity.CreatePositive(1).Value)],
            clock).Value;
        reservationRepo.Add(reservation);

        // OrderGroupPlaced occurred at T+9m58s (valid), delivered to Inventory at T+10m05s (7s broker lag) while still Active.
        DateTimeOffset placedAt = BaseTime.AddMinutes(9).AddSeconds(58);
        clock.Advance(TimeSpan.FromMinutes(10).Add(TimeSpan.FromSeconds(5)));

        OnOrderGroupPlacedHandler handler = new(
            reservationRepo,
            atomicUpdater,
            clock,
            NullLogger<OnOrderGroupPlacedHandler>.Instance);

        await handler.HandleAsync(CreateContext(CreateEvent(orderGroupId, buyerId, [], placedAt)), ct);

        Assert.Equal(ReservationStatus.Committed, reservation.Status);
        Assert.Equal(placedAt, reservation.CommittedAt);
        Assert.Single(atomicUpdater.CommitCalls);
    }

    [Fact]
    public async Task HandleAsync_WhenMissingOrAlreadyExpiredOrReleased_IsNoOp_AndInvalidOrFailedCommitThrows()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        FakeReservationRepository reservationRepo = new();
        FakeAtomicStockUpdater atomicUpdater = new();

        OnOrderGroupPlacedHandler handler = new(
            reservationRepo,
            atomicUpdater,
            clock,
            NullLogger<OnOrderGroupPlacedHandler>.Instance);

        // Empty OrderGroupId -> NonRetryableIntegrationEventException.
        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(() =>
            handler.HandleAsync(CreateContext(CreateEvent(Guid.Empty, Guid.CreateVersion7(BaseTime), [], BaseTime)), ct));

        // Missing reservation -> no-op.
        await handler.HandleAsync(CreateContext(CreateEvent(Guid.CreateVersion7(BaseTime), Guid.CreateVersion7(BaseTime), [], BaseTime)), ct);
        Assert.Empty(atomicUpdater.CommitCalls);

        // Already expired reservation -> no-op (must not call TryCommitAsync).
        Guid expiredOrderGroupId = Guid.CreateVersion7(BaseTime);
        Reservation expired = Reservation.Create(
            expiredOrderGroupId,
            Guid.CreateVersion7(BaseTime),
            [(StockItemId.New(clock), SkuId.From(Guid.CreateVersion7(BaseTime)), Quantity.CreatePositive(1).Value)],
            clock).Value;
        clock.Advance(TimeSpan.FromMinutes(11));
        Assert.True(expired.Expire(clock).IsSuccess);
        reservationRepo.Add(expired);

        await handler.HandleAsync(CreateContext(CreateEvent(expiredOrderGroupId, expired.BuyerId, [expired.Id.Value], BaseTime)), ct);
        Assert.Empty(atomicUpdater.CommitCalls);

        // Mismatched OrderGroupId for explicit ReservationId -> NonRetryableIntegrationEventException.
        Guid otherOrderGroupId = Guid.CreateVersion7(BaseTime);
        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(() =>
            handler.HandleAsync(CreateContext(CreateEvent(otherOrderGroupId, expired.BuyerId, [expired.Id.Value], BaseTime)), ct));

        // Active reservation where atomic SQL commit fails -> InvalidOperationException (rolls back consumer tx).
        Guid failOrderGroupId = Guid.CreateVersion7(BaseTime);
        Reservation active = Reservation.Create(
            failOrderGroupId,
            Guid.CreateVersion7(BaseTime),
            [(StockItemId.New(clock), SkuId.From(Guid.CreateVersion7(BaseTime)), Quantity.CreatePositive(2).Value)],
            clock).Value;
        reservationRepo.Add(active);
        atomicUpdater.OnCommit = _ => StockErrors.InsufficientReservedStock;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            handler.HandleAsync(CreateContext(CreateEvent(failOrderGroupId, active.BuyerId, [active.Id.Value], clock.GetUtcNow())), ct));
    }

    private static OrderGroupPlacedIntegrationEvent CreateEvent(
        Guid orderGroupId,
        Guid buyerId,
        IReadOnlyList<Guid> reservationIds,
        DateTimeOffset occurredAt) =>
        new(
            EventId: Guid.CreateVersion7(occurredAt),
            OccurredAt: occurredAt,
            OrderGroupId: orderGroupId,
            BuyerId: buyerId,
            PaymentIntentId: Guid.CreateVersion7(occurredAt),
            CouponCode: null,
            GrandTotalMinorUnits: 30_000,
            CurrencyCode: "EGP",
            ReservationIds: reservationIds,
            SubOrderIds: [Guid.CreateVersion7(occurredAt)]);

    private static ConsumeContext<OrderGroupPlacedIntegrationEvent> CreateContext(OrderGroupPlacedIntegrationEvent message) =>
        new(
            Message: message,
            EventId: message.EventId,
            EventType: OrderingEventTypes.OrderGroupPlaced,
            Version: 1,
            OccurredAt: message.OccurredAt,
            AggregateId: message.OrderGroupId.ToString("D"),
            AggregateVersion: 1,
            CorrelationId: null,
            CausationId: null,
            TraceParent: null,
            Attempt: 1,
            RetryCount: 0);

    private sealed class ActiveOnlyBatchClaimer(FakeReservationRepository repo) : IExpiredReservationBatchClaimer
    {
        public Task<IReadOnlyList<Reservation>> ClaimExpiredBatchAsync(
            DateTimeOffset asOfUtc,
            int batchSize,
            CancellationToken cancellationToken)
        {
            IReadOnlyList<Reservation> expired =
            [
                .. repo.Items
                    .Where(r => r.Status == ReservationStatus.Active && r.ExpiresAt <= asOfUtc)
                    .Take(batchSize),
            ];
            return Task.FromResult(expired);
        }
    }
}
