using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Application.PublicApi;
using Orbit.Modules.Inventory.Application.Reservations.CommitReservation;
using Orbit.Modules.Inventory.Application.Reservations.DomainEventHandlers;
using Orbit.Modules.Inventory.Application.Reservations.ReleaseReservation;
using Orbit.Modules.Inventory.Application.Reservations.ReserveStock;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Domain.Reservations;
using Orbit.Modules.Inventory.Domain.Reservations.Events;
using Orbit.Modules.Inventory.Domain.StockItems;

namespace Orbit.Modules.Inventory.Application.Tests.Reservations;

public sealed class ReservationHandlersTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ReserveStock_WhenStockAvailable_CreatesReservationAndEnqueuesLowStockWhenCrossed()
    {
        FakeTimeProvider clock = new(BaseTime);
        FakeReservationRepository reservationRepo = new();
        FakeInventoryOutbox outbox = new();
        FakeAtomicStockUpdater updater = new();
        StockItemId stockItemId = StockItemId.New(clock);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        SkuId skuId = SkuId.From(Guid.CreateVersion7(BaseTime));

        updater.OnReserve = _ => AtomicReserveResult.Success(
            [
                new ReservedStockItemSnapshot(
                    stockItemId,
                    storeId,
                    skuId,
                    QuantityReserved: 3,
                    OnHand: 5,
                    ReservedAfter: 3,
                    AvailableBefore: 5,
                    AvailableAfter: 2,
                    LowStockThreshold: 2),
            ]);

        ReserveStockCommandHandler handler = new(
            reservationRepo,
            updater,
            outbox,
            clock,
            NullLogger<ReserveStockCommandHandler>.Instance);

        Guid orderGroupId = Guid.CreateVersion7(BaseTime);
        Guid buyerId = Guid.CreateVersion7(BaseTime);

        Result<ReserveStockResultDto> result = await handler.HandleAsync(
            new ReserveStockCommand(orderGroupId, buyerId, [new ReserveStockLineRequestDto(skuId.Value, 3)]),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.Succeeded);
        Assert.NotNull(result.Value.ReservationId);
        Assert.Equal(BaseTime.AddMinutes(10), result.Value.ExpiresAt);
        Assert.Single(reservationRepo.Items);
        Assert.Equal(orderGroupId, reservationRepo.Items[0].OrderGroupId);
        Assert.Single(reservationRepo.Items[0].DomainEvents.OfType<StockReservedDomainEvent>());

        // StockLow integration event enqueued directly for threshold crossing
        Assert.Single(outbox.Messages);
        Assert.Equal(InventoryEventTypes.StockLow, outbox.Messages[0].EventType);
        StockLowIntegrationEvent lowEvent = Assert.IsType<StockLowIntegrationEvent>(outbox.Messages[0].Payload);
        Assert.Equal(skuId.Value, lowEvent.SkuId);
        Assert.Equal(2, lowEvent.Available);
    }

    [Fact]
    public async Task ReserveStock_WhenInsufficientStock_EnqueuesFailureEventAndPersistsNoReservation()
    {
        FakeTimeProvider clock = new(BaseTime);
        FakeReservationRepository reservationRepo = new();
        FakeInventoryOutbox outbox = new();
        FakeAtomicStockUpdater updater = new();
        SkuId failedSku = SkuId.From(Guid.CreateVersion7(BaseTime));

        updater.OnReserve = _ => AtomicReserveResult.Failure(
            StockErrors.InsufficientStock,
            failedSku,
            requestedQuantity: 4,
            availableQuantity: 1);

        ReserveStockCommandHandler handler = new(
            reservationRepo,
            updater,
            outbox,
            clock,
            NullLogger<ReserveStockCommandHandler>.Instance);

        Guid orderGroupId = Guid.CreateVersion7(BaseTime);
        Result<ReserveStockResultDto> result = await handler.HandleAsync(
            new ReserveStockCommand(
                orderGroupId,
                Guid.CreateVersion7(BaseTime),
                [new ReserveStockLineRequestDto(failedSku.Value, 4)]),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.False(result.Value.Succeeded);
        Assert.Null(result.Value.ReservationId);
        Assert.Equal(StockErrors.InsufficientStock.Code, result.Value.ErrorCode);
        Assert.Equal(failedSku.Value, result.Value.FailedSkuId);
        Assert.Empty(reservationRepo.Items);

        Assert.Single(outbox.Messages);
        Assert.Equal(InventoryEventTypes.StockReservationFailed, outbox.Messages[0].EventType);
        StockReservationFailedIntegrationEvent failedEvent =
            Assert.IsType<StockReservationFailedIntegrationEvent>(outbox.Messages[0].Payload);
        Assert.Equal(orderGroupId, failedEvent.OrderGroupId);
        Assert.Equal(failedSku.Value, failedEvent.FailedSkuId);
        Assert.Equal(4, failedEvent.RequestedQuantity);
        Assert.Equal(1, failedEvent.AvailableQuantity);
    }

    [Fact]
    public async Task ReserveStock_WhenOrderGroupAlreadyReserved_ReturnsConflict()
    {
        FakeTimeProvider clock = new(BaseTime);
        FakeReservationRepository reservationRepo = new();
        FakeInventoryOutbox outbox = new();
        FakeAtomicStockUpdater updater = new();

        Guid orderGroupId = Guid.CreateVersion7(BaseTime);
        SkuId skuId = SkuId.From(Guid.CreateVersion7(BaseTime));
        Reservation existing = Reservation.Create(
            orderGroupId,
            Guid.CreateVersion7(BaseTime),
            [(StockItemId.New(clock), skuId, Quantity.CreatePositive(1).Value)],
            clock).Value;
        reservationRepo.Add(existing);

        ReserveStockCommandHandler handler = new(
            reservationRepo,
            updater,
            outbox,
            clock,
            NullLogger<ReserveStockCommandHandler>.Instance);

        Result<ReserveStockResultDto> result = await handler.HandleAsync(
            new ReserveStockCommand(
                orderGroupId,
                Guid.CreateVersion7(BaseTime),
                [new ReserveStockLineRequestDto(skuId.Value, 1)]),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure);
        Assert.Equal(ReservationErrors.AlreadyExists, result.Error);
        Assert.Empty(updater.ReserveCalls);
    }

    [Fact]
    public void ReserveStockValidator_RejectsEmptyLinesAndDuplicateSkus()
    {
        ReserveStockCommandValidator validator = new();
        Guid sku = Guid.CreateVersion7(BaseTime);

        var emptyResult = validator.Validate(new ReserveStockCommand(Guid.CreateVersion7(BaseTime), Guid.CreateVersion7(BaseTime), []));
        Assert.False(emptyResult.IsValid);

        var duplicateResult = validator.Validate(new ReserveStockCommand(
            Guid.CreateVersion7(BaseTime),
            Guid.CreateVersion7(BaseTime),
            [new(sku, 1), new(sku, 2)]));
        Assert.False(duplicateResult.IsValid);
    }

    [Fact]
    public async Task CommitReservation_TransitionsActiveReservationAndCallsAtomicCommit()
    {
        FakeTimeProvider clock = new(BaseTime);
        FakeReservationRepository reservationRepo = new();
        FakeAtomicStockUpdater updater = new();
        StockItemId itemId = StockItemId.New(clock);
        SkuId skuId = SkuId.From(Guid.CreateVersion7(BaseTime));

        Reservation reservation = Reservation.Create(
            Guid.CreateVersion7(BaseTime),
            Guid.CreateVersion7(BaseTime),
            [(itemId, skuId, Quantity.CreatePositive(2).Value)],
            clock).Value;
        reservation.ClearDomainEvents();
        reservationRepo.Add(reservation);

        CommitReservationCommandHandler handler = new(
            reservationRepo,
            updater,
            clock,
            NullLogger<CommitReservationCommandHandler>.Instance);

        Result result = await handler.HandleAsync(
            new CommitReservationCommand(reservation.Id.Value),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(ReservationStatus.Committed, reservation.Status);
        Assert.Single(updater.CommitCalls);
        Assert.Single(reservation.DomainEvents.OfType<ReservationCommittedDomainEvent>());

        // Expired reservation cannot be committed
        Reservation expired = Reservation.Create(
            Guid.CreateVersion7(BaseTime),
            Guid.CreateVersion7(BaseTime),
            [(itemId, skuId, Quantity.CreatePositive(1).Value)],
            clock).Value;
        reservationRepo.Add(expired);
        clock.Advance(TimeSpan.FromMinutes(10));

        Result expiredCommit = await handler.HandleAsync(
            new CommitReservationCommand(expired.Id.Value),
            TestContext.Current.CancellationToken);
        Assert.True(expiredCommit.IsFailure);
        Assert.Equal(ReservationErrors.ReservationExpired, expiredCommit.Error);
    }

    [Fact]
    public async Task ReleaseReservation_TransitionsActiveReservationAndCallsAtomicRelease()
    {
        FakeTimeProvider clock = new(BaseTime);
        FakeReservationRepository reservationRepo = new();
        FakeAtomicStockUpdater updater = new();
        Reservation reservation = Reservation.Create(
            Guid.CreateVersion7(BaseTime),
            Guid.CreateVersion7(BaseTime),
            [(StockItemId.New(clock), SkuId.From(Guid.CreateVersion7(BaseTime)), Quantity.CreatePositive(2).Value)],
            clock).Value;
        reservation.ClearDomainEvents();
        reservationRepo.Add(reservation);

        ReleaseReservationCommandHandler handler = new(
            reservationRepo,
            updater,
            clock,
            NullLogger<ReleaseReservationCommandHandler>.Instance);

        Result result = await handler.HandleAsync(
            new ReleaseReservationCommand(reservation.Id.Value, "Payment declined"),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(ReservationStatus.Released, reservation.Status);
        Assert.Equal("Payment declined", reservation.ReleaseReason);
        Assert.Single(updater.ReleaseCalls);
        Assert.Single(reservation.DomainEvents.OfType<ReservationReleasedDomainEvent>());
    }

    [Fact]
    public async Task DomainEventHandlers_EnqueueStableInventoryIntegrationEvents()
    {
        FakeTimeProvider clock = new(BaseTime);
        FakeInventoryOutbox outbox = new();
        ReservationId reservationId = ReservationId.New(clock);
        Guid orderGroupId = Guid.CreateVersion7(BaseTime);
        StockItemId stockItemId = StockItemId.New(clock);
        SkuId skuId = SkuId.From(Guid.CreateVersion7(BaseTime));

        await new StockReservedDomainEventHandler(outbox).HandleAsync(
            new DomainEventNotification<StockReservedDomainEvent>(
                new StockReservedDomainEvent(
                    reservationId,
                    orderGroupId,
                    BaseTime.AddMinutes(10),
                    [new ReservedLineSnapshot(stockItemId, skuId, 2)],
                    clock)),
            TestContext.Current.CancellationToken);

        await new ReservationCommittedDomainEventHandler(outbox).HandleAsync(
            new DomainEventNotification<ReservationCommittedDomainEvent>(
                new ReservationCommittedDomainEvent(reservationId, orderGroupId, clock)),
            TestContext.Current.CancellationToken);

        await new ReservationReleasedDomainEventHandler(outbox).HandleAsync(
            new DomainEventNotification<ReservationReleasedDomainEvent>(
                new ReservationReleasedDomainEvent(reservationId, orderGroupId, "Cancelled", clock)),
            TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                InventoryEventTypes.StockReserved,
                InventoryEventTypes.ReservationCommitted,
                InventoryEventTypes.ReservationReleased,
            ],
            outbox.Messages.Select(static m => m.EventType).ToArray());
    }

    [Fact]
    public async Task InventoryApi_DelegatesReadsAndCommandsCleanly()
    {
        StubDispatcher dispatcher = new();
        FakeStockItemReadRepository stockReads = new();
        FakeReservationReadRepository reservationReads = new();
        Guid skuId = Guid.CreateVersion7(BaseTime);
        Guid reservationId = Guid.CreateVersion7(BaseTime);

        StockItemDto stockDto = new(
            Guid.CreateVersion7(BaseTime),
            Guid.CreateVersion7(BaseTime),
            skuId,
            Guid.CreateVersion7(BaseTime),
            "SKU-1",
            10,
            2,
            8,
            1,
            true,
            BaseTime);
        stockReads.BySkuId[skuId] = stockDto;

        ReservationDto reservationDto = new(
            reservationId,
            Guid.CreateVersion7(BaseTime),
            Guid.CreateVersion7(BaseTime),
            "Active",
            BaseTime,
            BaseTime.AddMinutes(10),
            null,
            null,
            null,
            null,
            []);
        reservationReads.ById[reservationId] = reservationDto;

        dispatcher.OnSend = (req, _) => req switch
        {
            ReserveStockCommand => Task.FromResult<object>(
                Result.Failure<ReserveStockResultDto>(ReservationErrors.AlreadyExists)),
            CommitReservationCommand => Task.FromResult<object>(Result.Success()),
            ReleaseReservationCommand => Task.FromResult<object>(Result.Failure(ReservationErrors.ReservationNotFound)),
            _ => throw new InvalidOperationException($"Unexpected request {req.GetType().Name}"),
        };

        InventoryApi api = new(dispatcher, stockReads, reservationReads);

        Assert.Equal(stockDto, await api.GetStockAsync(skuId, TestContext.Current.CancellationToken));
        Assert.Single(await api.GetStockBySkuIdsAsync([skuId], TestContext.Current.CancellationToken));
        Assert.Equal(reservationDto, await api.GetReservationAsync(reservationId, TestContext.Current.CancellationToken));

        ReserveStockResultDto reserveRes = await api.ReserveStockAsync(
            new ReserveStockRequestDto(Guid.CreateVersion7(BaseTime), Guid.CreateVersion7(BaseTime), [new(skuId, 1)]),
            TestContext.Current.CancellationToken);
        Assert.False(reserveRes.Succeeded);
        Assert.Equal(ReservationErrors.AlreadyExists.Code, reserveRes.ErrorCode);

        ReservationOperationResultDto commitRes = await api.CommitReservationAsync(reservationId, TestContext.Current.CancellationToken);
        Assert.True(commitRes.Succeeded);

        ReservationOperationResultDto releaseRes = await api.ReleaseReservationAsync(reservationId, "Cancel", TestContext.Current.CancellationToken);
        Assert.False(releaseRes.Succeeded);
        Assert.Equal(ReservationErrors.ReservationNotFound.Code, releaseRes.ErrorCode);
    }
}
