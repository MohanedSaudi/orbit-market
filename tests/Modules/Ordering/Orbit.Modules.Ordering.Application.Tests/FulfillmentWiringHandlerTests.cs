using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Application.IntegrationEventHandlers;
using Orbit.Modules.Ordering.Application.Orders.CloseReturnWindows;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Ordering.Domain.Orders.Events;

namespace Orbit.Modules.Ordering.Application.Tests;

public sealed class FulfillmentWiringHandlerTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task OnShipmentCreated_WhenPacked_MarksShippedAndIsIdempotentOnReplay()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseNow);
        FakeSubOrderRepository repo = new();
        SubOrder subOrder = CreatePackedSubOrder(clock);
        repo.Items.Add(subOrder);

        var handler = new OnShipmentCreatedHandler(repo, clock, NullLogger<OnShipmentCreatedHandler>.Instance);
        Guid shipmentId = Guid.CreateVersion7();
        ShipmentCreatedIntegrationEvent evt = new(
            Guid.CreateVersion7(),
            BaseNow,
            shipmentId,
            subOrder.Id.Value,
            subOrder.StoreId,
            "bosta",
            "BOSTA-001");

        await handler.HandleAsync(CreateContext(evt, FulfillmentEventTypes.ShipmentCreated), ct);

        Assert.Equal(SubOrderStatus.Shipped, subOrder.Status);
        Assert.Equal(shipmentId, subOrder.ShipmentId);
        Assert.Contains(subOrder.DomainEvents, e => e is OrderShippedDomainEvent);

        // Replay is an idempotent no-op
        int eventCount = subOrder.DomainEvents.Count;
        await handler.HandleAsync(CreateContext(evt, FulfillmentEventTypes.ShipmentCreated), ct);
        Assert.Equal(SubOrderStatus.Shipped, subOrder.Status);
        Assert.Equal(eventCount, subOrder.DomainEvents.Count);
    }

    [Fact]
    public async Task OnShipmentDelivered_WhenShipped_Opens14DayReturnWindowUsingTimeProvider()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseNow);
        FakeSubOrderRepository repo = new();
        SubOrder subOrder = CreatePackedSubOrder(clock);
        Guid shipmentId = Guid.CreateVersion7();
        Assert.True(subOrder.MarkShipped(shipmentId, clock).IsSuccess);
        repo.Items.Add(subOrder);

        clock.Advance(TimeSpan.FromDays(2));
        DateTimeOffset expectedDeliveredAt = clock.GetUtcNow();
        var handler = new OnShipmentDeliveredHandler(repo, clock, NullLogger<OnShipmentDeliveredHandler>.Instance);
        ShipmentDeliveredIntegrationEvent evt = new(
            Guid.CreateVersion7(),
            expectedDeliveredAt.AddHours(-3),
            shipmentId,
            subOrder.Id.Value,
            "bosta",
            "BOSTA-001",
            expectedDeliveredAt.AddHours(-3));

        await handler.HandleAsync(CreateContext(evt, FulfillmentEventTypes.ShipmentDelivered), ct);

        Assert.Equal(SubOrderStatus.Delivered, subOrder.Status);
        Assert.Equal(expectedDeliveredAt, subOrder.DeliveredAt);
        Assert.Equal(expectedDeliveredAt.AddDays(14), subOrder.ReturnWindowClosesAt);
        Assert.Contains(subOrder.DomainEvents, e => e is OrderDeliveredDomainEvent);

        // Replay is idempotent no-op
        int eventCount = subOrder.DomainEvents.Count;
        await handler.HandleAsync(CreateContext(evt, FulfillmentEventTypes.ShipmentDelivered), ct);
        Assert.Equal(eventCount, subOrder.DomainEvents.Count);
    }

    [Fact]
    public async Task OnShipmentDelivered_WhenStillPackedOutOfOrder_ThrowsRetryableException()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseNow);
        FakeSubOrderRepository repo = new();
        SubOrder subOrder = CreatePackedSubOrder(clock);
        repo.Items.Add(subOrder);

        var handler = new OnShipmentDeliveredHandler(repo, clock, NullLogger<OnShipmentDeliveredHandler>.Instance);
        ShipmentDeliveredIntegrationEvent evt = new(
            Guid.CreateVersion7(),
            BaseNow,
            Guid.CreateVersion7(),
            subOrder.Id.Value,
            "bosta",
            "BOSTA-OOB",
            BaseNow);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            handler.HandleAsync(CreateContext(evt, FulfillmentEventTypes.ShipmentDelivered), ct));

        Assert.Equal(SubOrderStatus.Packed, subOrder.Status);
    }

    [Fact]
    public async Task CloseReturnWindowsCommand_ClosesOnlyElapsedDeliveredSubOrdersAndRaisesReturnWindowClosed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseNow);
        FakeSubOrderRepository repo = new();

        SubOrder older = CreatePackedSubOrder(clock);
        Assert.True(older.MarkShipped(Guid.CreateVersion7(), clock).IsSuccess);
        Assert.True(older.MarkDelivered(clock).IsSuccess);
        repo.Items.Add(older);

        clock.Advance(TimeSpan.FromDays(5));
        SubOrder newer = CreatePackedSubOrder(clock);
        Assert.True(newer.MarkShipped(Guid.CreateVersion7(), clock).IsSuccess);
        Assert.True(newer.MarkDelivered(clock).IsSuccess);
        repo.Items.Add(newer);

        // Advance to Day 14 for 'older' (Day 9 for 'newer')
        clock.Advance(TimeSpan.FromDays(9));
        var claimer = new FakeReturnWindowBatchClaimer(repo);
        var handler = new CloseReturnWindowsCommandHandler(claimer, clock, NullLogger<CloseReturnWindowsCommandHandler>.Instance);

        Result<CloseReturnWindowsResult> result = await handler.HandleAsync(new CloseReturnWindowsCommand(100), ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(1, result.Value.ClosedCount);
        Assert.Equal(SubOrderStatus.Completed, older.Status);
        Assert.Contains(older.DomainEvents, e => e is ReturnWindowClosedDomainEvent);
        Assert.Contains(older.DomainEvents, e => e is OrderCompletedDomainEvent);
        Assert.Equal(SubOrderStatus.Delivered, newer.Status);
    }

    private static SubOrder CreatePackedSubOrder(TimeProvider clock)
    {
        Guid storeId = Guid.CreateVersion7();
        Address address = Address.Create("Mona", "+201001234567", "14 Maadi St", null, "Cairo", "EG-C", "11728", "EG").Value;
        Money unitPrice = Money.FromMinorUnits(10_000, Currency.Egp).Value;
        PriceSnapshot snapshot = PriceSnapshot.CreateFromAmounts(
            unitPrice,
            unitPrice,
            Money.Zero(Currency.Egp),
            unitPrice,
            0.14m,
            Money.FromMinorUnits(1_228, Currency.Egp).Value,
            0.10m,
            clock.GetUtcNow()).Value;
        SubOrder subOrder = SubOrder.Place(
            OrderGroupId.New(clock),
            Guid.CreateVersion7(),
            storeId,
            address,
            Money.FromMinorUnits(5_000, Currency.Egp).Value,
            [new OrderLineInput(storeId, Guid.CreateVersion7(), "SKU-FUL-01", Quantity.CreatePositive(1).Value, snapshot)],
            clock).Value;
        Assert.True(subOrder.Confirm(clock).IsSuccess);
        Assert.True(subOrder.Pack(clock).IsSuccess);
        return subOrder;
    }

    private static ConsumeContext<T> CreateContext<T>(T message, string eventType)
        where T : class =>
        new(
            Message: message,
            EventId: Guid.CreateVersion7(),
            EventType: eventType,
            Version: 1,
            OccurredAt: BaseNow,
            AggregateId: Guid.CreateVersion7().ToString("D"),
            AggregateVersion: 1,
            CorrelationId: null,
            CausationId: null,
            TraceParent: null,
            Attempt: 1,
            RetryCount: 0);

    private sealed class FakeReturnWindowBatchClaimer(FakeSubOrderRepository repo) : IReturnWindowBatchClaimer
    {
        public Task<IReadOnlyList<SubOrder>> ClaimElapsedBatchAsync(
            DateTimeOffset asOfUtc,
            int batchSize,
            CancellationToken cancellationToken)
        {
            IReadOnlyList<SubOrder> eligible =
            [
                .. repo.Items
                    .Where(so => so.Status == SubOrderStatus.Delivered
                        && so.ReturnWindowClosesAt.HasValue
                        && so.ReturnWindowClosesAt.Value <= asOfUtc)
                    .OrderBy(so => so.ReturnWindowClosesAt)
                    .Take(batchSize),
            ];
            return Task.FromResult(eligible);
        }
    }
}
