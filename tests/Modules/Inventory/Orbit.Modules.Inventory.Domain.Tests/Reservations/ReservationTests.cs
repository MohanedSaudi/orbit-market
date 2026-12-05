using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Domain.Reservations;
using Orbit.Modules.Inventory.Domain.Reservations.Events;
using Orbit.Modules.Inventory.Domain.StockItems;

namespace Orbit.Modules.Inventory.Domain.Tests.Reservations;

public sealed class ReservationTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_AtTimeT_SetsExpiresAtToTPlus10MinutesViaTimeProvider()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid orderGroupId = StronglyTypedId.NewGuid(clock);
        Guid buyerId = StronglyTypedId.NewGuid(clock);
        StockItemId stockItemId = StockItemId.New(clock);
        SkuId skuId = SkuId.From(StronglyTypedId.NewGuid(clock));

        Result<Reservation> result = Reservation.Create(
            orderGroupId,
            buyerId,
            [(stockItemId, skuId, Quantity.CreatePositive(2).Value)],
            clock);

        Assert.True(result.IsSuccess);
        Reservation reservation = result.Value;
        Assert.Equal(BaseTime, reservation.CreatedAt);
        Assert.Equal(BaseTime.AddMinutes(10), reservation.ExpiresAt);
        Assert.Equal(ReservationStatus.Active, reservation.Status);
        Assert.Equal(orderGroupId, reservation.OrderGroupId);
        Assert.Equal(buyerId, reservation.BuyerId);
        Assert.False(reservation.IsExpiredAt(BaseTime.AddMinutes(9).AddSeconds(59)));
        Assert.True(reservation.IsExpiredAt(BaseTime.AddMinutes(10)));

        StockReservedDomainEvent reservedEvent = Assert.Single(reservation.DomainEvents.OfType<StockReservedDomainEvent>());
        Assert.Equal(reservation.Id, reservedEvent.ReservationId);
        Assert.Equal(orderGroupId, reservedEvent.OrderGroupId);
        Assert.Equal(BaseTime.AddMinutes(10), reservedEvent.ExpiresAt);
        Assert.Single(reservedEvent.Lines);
    }

    [Fact]
    public void Create_SortsLinesBySkuIdAscendingDeterministically()
    {
        FakeTimeProvider clock = new(BaseTime);
        SkuId highSku = SkuId.From(Guid.Parse("ffffffff-0000-7000-8000-000000000003"));
        SkuId lowSku = SkuId.From(Guid.Parse("00000001-0000-7000-8000-000000000001"));
        SkuId midSku = SkuId.From(Guid.Parse("7fffffff-0000-7000-8000-000000000002"));

        Result<Reservation> result = Reservation.Create(
            StronglyTypedId.NewGuid(clock),
            StronglyTypedId.NewGuid(clock),
            [
                (StockItemId.New(clock), highSku, Quantity.CreatePositive(1).Value),
                (StockItemId.New(clock), lowSku, Quantity.CreatePositive(2).Value),
                (StockItemId.New(clock), midSku, Quantity.CreatePositive(3).Value),
            ],
            clock);

        Assert.True(result.IsSuccess);
        SkuId[] orderedSkus = [.. result.Value.Lines.Select(line => line.SkuId)];
        Assert.Equal([lowSku, midSku, highSku], orderedSkus);
        Assert.All(result.Value.Lines, line => Assert.Equal(result.Value.Id, line.ReservationId));
    }

    [Fact]
    public void Create_WithInvalidArguments_ReturnsExpectedValidationErrors()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid orderGroupId = StronglyTypedId.NewGuid(clock);
        Guid buyerId = StronglyTypedId.NewGuid(clock);
        StockItemId stockItemId = StockItemId.New(clock);
        SkuId skuId = SkuId.From(StronglyTypedId.NewGuid(clock));

        Assert.Equal(
            ReservationErrors.InvalidOrderGroupId,
            Reservation.Create(Guid.Empty, buyerId, [(stockItemId, skuId, Quantity.CreatePositive(1).Value)], clock).Error);

        Assert.Equal(
            ReservationErrors.InvalidBuyerId,
            Reservation.Create(orderGroupId, Guid.Empty, [(stockItemId, skuId, Quantity.CreatePositive(1).Value)], clock).Error);

        Assert.Equal(
            ReservationErrors.EmptyLines,
            Reservation.Create(orderGroupId, buyerId, [], clock).Error);

        Assert.Equal(
            ReservationErrors.InvalidQuantity,
            Reservation.Create(orderGroupId, buyerId, [(stockItemId, skuId, Quantity.Zero)], clock).Error);

        Assert.Equal(
            ReservationErrors.DuplicateSku,
            Reservation.Create(
                orderGroupId,
                buyerId,
                [
                    (stockItemId, skuId, Quantity.CreatePositive(1).Value),
                    (StockItemId.New(clock), skuId, Quantity.CreatePositive(2).Value),
                ],
                clock).Error);
    }

    [Fact]
    public void ReservationPolicy_ValidatesTtlRange_AndComputesExpiresAt()
    {
        Assert.Equal(TimeSpan.FromMinutes(10), ReservationPolicy.DefaultTtl);
        Assert.Equal(ReservationErrors.InvalidTtl, ReservationPolicy.Create(TimeSpan.Zero).Error);
        Assert.Equal(ReservationErrors.InvalidTtl, ReservationPolicy.Create(TimeSpan.FromMinutes(-5)).Error);
        Assert.Equal(ReservationErrors.InvalidTtl, ReservationPolicy.Create(TimeSpan.FromHours(25)).Error);

        Result<ReservationPolicy> custom = ReservationPolicy.Create(TimeSpan.FromMinutes(15));
        Assert.True(custom.IsSuccess);
        Assert.Equal(BaseTime.AddMinutes(15), custom.Value.ComputeExpiresAt(BaseTime));

        FakeTimeProvider clock = new(BaseTime);
        Result<Reservation> reservation = Reservation.Create(
            StronglyTypedId.NewGuid(clock),
            StronglyTypedId.NewGuid(clock),
            [(StockItemId.New(clock), SkuId.From(StronglyTypedId.NewGuid(clock)), Quantity.CreatePositive(1).Value)],
            clock,
            custom.Value);

        Assert.True(reservation.IsSuccess);
        Assert.Equal(BaseTime.AddMinutes(15), reservation.Value.ExpiresAt);
    }

    [Fact]
    public void Commit_BeforeExpiresAt_TransitionsToCommitted_AndBlocksFurtherTransitions()
    {
        FakeTimeProvider clock = new(BaseTime);
        Reservation reservation = CreateActiveReservation(clock);
        reservation.ClearDomainEvents();
        clock.Advance(TimeSpan.FromMinutes(5));

        Result committed = reservation.Commit(clock);

        Assert.True(committed.IsSuccess);
        Assert.Equal(ReservationStatus.Committed, reservation.Status);
        Assert.Equal(BaseTime.AddMinutes(5), reservation.CommittedAt);
        Assert.False(reservation.IsExpiredAt(BaseTime.AddHours(1)));

        ReservationCommittedDomainEvent ev = Assert.Single(reservation.DomainEvents.OfType<ReservationCommittedDomainEvent>());
        Assert.Equal(reservation.Id, ev.ReservationId);
        Assert.Equal(reservation.OrderGroupId, ev.OrderGroupId);

        Assert.Equal(ReservationErrors.AlreadyCommitted, reservation.Commit(clock).Error);
        Assert.Equal(ReservationErrors.AlreadyCommitted, reservation.Release("cancel", clock).Error);
        Assert.Equal(ReservationErrors.AlreadyCommitted, reservation.Expire(clock).Error);
    }

    [Fact]
    public void Commit_AtOrAfterExpiresAt_ReturnsReservationExpired()
    {
        FakeTimeProvider clock = new(BaseTime);
        Reservation reservation = CreateActiveReservation(clock);
        clock.Advance(TimeSpan.FromMinutes(10));

        Result result = reservation.Commit(clock);

        Assert.True(result.IsFailure);
        Assert.Equal(ReservationErrors.ReservationExpired, result.Error);
        Assert.Equal(ReservationStatus.Active, reservation.Status);
    }

    [Fact]
    public void Release_ValidatesReason_TransitionsToReleased_AndBlocksFurtherTransitions()
    {
        FakeTimeProvider clock = new(BaseTime);
        Reservation reservation = CreateActiveReservation(clock);
        reservation.ClearDomainEvents();

        Assert.Equal(ReservationErrors.InvalidReleaseReason, reservation.Release("   ", clock).Error);
        Assert.Equal(ReservationErrors.InvalidReleaseReason, reservation.Release(new string('x', 501), clock).Error);

        clock.Advance(TimeSpan.FromMinutes(2));
        Result released = reservation.Release("  payment_declined  ", clock);

        Assert.True(released.IsSuccess);
        Assert.Equal(ReservationStatus.Released, reservation.Status);
        Assert.Equal(BaseTime.AddMinutes(2), reservation.ReleasedAt);
        Assert.Equal("payment_declined", reservation.ReleaseReason);

        ReservationReleasedDomainEvent ev = Assert.Single(reservation.DomainEvents.OfType<ReservationReleasedDomainEvent>());
        Assert.Equal("payment_declined", ev.Reason);

        Assert.Equal(ReservationErrors.AlreadyReleased, reservation.Commit(clock).Error);
        Assert.Equal(ReservationErrors.AlreadyReleased, reservation.Release("again", clock).Error);
        Assert.Equal(ReservationErrors.AlreadyReleased, reservation.Expire(clock).Error);
    }

    [Fact]
    public void ReleaseLines_RemovesOnlyMatchingActiveLines_AndRejectsInvalidStatesOrEmptyMatches()
    {
        FakeTimeProvider clock = new(BaseTime);
        StockItemId item1 = StockItemId.New(clock);
        StockItemId item2 = StockItemId.New(clock);
        Reservation reservation = Reservation.Create(
            StronglyTypedId.NewGuid(clock),
            StronglyTypedId.NewGuid(clock),
            [
                (item1, SkuId.From(StronglyTypedId.NewGuid(clock)), Quantity.CreatePositive(2).Value),
                (item2, SkuId.From(StronglyTypedId.NewGuid(clock)), Quantity.CreatePositive(3).Value),
            ],
            clock).Value;

        Assert.Equal(ReservationErrors.EmptyLines, reservation.ReleaseLines([]).Error);
        Assert.Equal(ReservationErrors.EmptyLines, reservation.ReleaseLines([StockItemId.New(clock)]).Error);

        Result removed = reservation.ReleaseLines([item1]);
        Assert.True(removed.IsSuccess);
        Assert.Equal(ReservationStatus.Active, reservation.Status);
        ReservationLine remaining = Assert.Single(reservation.Lines);
        Assert.Equal(item2, remaining.StockItemId);

        Assert.True(reservation.Commit(clock).IsSuccess);
        Assert.Equal(ReservationErrors.AlreadyCommitted, reservation.ReleaseLines([item2]).Error);
    }

    [Fact]
    public void Expire_RejectsBeforeTtl_AndSucceedsAtOrAfterTtl()
    {
        FakeTimeProvider clock = new(BaseTime);
        Reservation reservation = CreateActiveReservation(clock);
        reservation.ClearDomainEvents();

        clock.Advance(TimeSpan.FromMinutes(9));
        Assert.Equal(ReservationErrors.NotYetExpired, reservation.Expire(clock).Error);
        Assert.Equal(ReservationStatus.Active, reservation.Status);

        clock.Advance(TimeSpan.FromMinutes(1));
        Result expired = reservation.Expire(clock);

        Assert.True(expired.IsSuccess);
        Assert.Equal(ReservationStatus.Expired, reservation.Status);
        Assert.Equal(BaseTime.AddMinutes(10), reservation.ExpiredAt);
        Assert.True(reservation.IsExpiredAt(BaseTime.AddMinutes(10)));

        ReservationExpiredDomainEvent ev = Assert.Single(reservation.DomainEvents.OfType<ReservationExpiredDomainEvent>());
        Assert.Equal(reservation.Id, ev.ReservationId);
        Assert.Equal(reservation.OrderGroupId, ev.OrderGroupId);

        Assert.Equal(ReservationErrors.AlreadyExpired, reservation.Commit(clock).Error);
        Assert.Equal(ReservationErrors.AlreadyExpired, reservation.Release("cancel", clock).Error);
        Assert.Equal(ReservationErrors.AlreadyExpired, reservation.Expire(clock).Error);
    }

    [Fact]
    public void ReservationIds_AndFailedEvent_WorkAsExpected()
    {
        FakeTimeProvider clock = new(BaseTime);
        ReservationId reservationId = ReservationId.New(clock);
        ReservationLineId lineId = ReservationLineId.New(clock);
        SkuId skuId = SkuId.From(StronglyTypedId.NewGuid(clock));

        Assert.Equal(reservationId, ReservationId.From(reservationId.Value));
        Assert.Equal(lineId, ReservationLineId.From(lineId.Value));
        Assert.Throws<ArgumentException>(() => ReservationId.From(Guid.Empty));
        Assert.Throws<ArgumentException>(() => ReservationLineId.From(Guid.Empty));

        StockReservationFailedDomainEvent failed = new(
            StronglyTypedId.NewGuid(clock),
            skuId,
            requestedQuantity: 5,
            availableQuantity: 2,
            StockErrors.InsufficientStock.Code,
            clock);

        Assert.Equal(skuId, failed.FailedSkuId);
        Assert.Equal(5, failed.RequestedQuantity);
        Assert.Equal(2, failed.AvailableQuantity);
        Assert.Equal(StockErrors.InsufficientStock.Code, failed.ReasonCode);
        Assert.Equal(BaseTime, failed.OccurredAt);
    }

    private static Reservation CreateActiveReservation(FakeTimeProvider clock)
    {
        Result<Reservation> result = Reservation.Create(
            StronglyTypedId.NewGuid(clock),
            StronglyTypedId.NewGuid(clock),
            [(StockItemId.New(clock), SkuId.From(StronglyTypedId.NewGuid(clock)), Quantity.CreatePositive(2).Value)],
            clock);

        Assert.True(result.IsSuccess);
        return result.Value;
    }
}
