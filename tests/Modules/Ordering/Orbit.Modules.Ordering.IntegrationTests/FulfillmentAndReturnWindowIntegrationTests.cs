using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Application.Abstractions;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Ordering.Infrastructure.Jobs;
using Orbit.Modules.Ordering.IntegrationTests.Fixtures;

namespace Orbit.Modules.Ordering.IntegrationTests;

[Collection(OrderingIntegrationSuite.Name)]
[Trait("Category", "Integration")]
public sealed class FulfillmentAndReturnWindowIntegrationTests(OrderingIntegrationFixture fixture)
{
    [Fact]
    public async Task ShipmentCreatedDeliveredAndCloseReturnWindowsJob_Opens14DayWindowAndEmitsReturnWindowClosed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid shipmentId = Guid.CreateVersion7();

        SubOrder subOrder = CreatePackedSubOrder(buyerId, storeId, fixture.Clock);
        await using (AsyncServiceScope seedScope = fixture.CreateScope())
        {
            IOrderingUnitOfWork uow = seedScope.ServiceProvider.GetRequiredService<IOrderingUnitOfWork>();
            ISubOrderRepository subOrders = seedScope.ServiceProvider.GetRequiredService<ISubOrderRepository>();
            await using var tx = await uow.BeginTransactionAsync(ct);
            await subOrders.AddRangeAsync([subOrder], ct);
            await tx.CommitAsync(ct);
        }

        // 1. ShipmentCreated -> Packed -> Shipped + stages OrderShipped
        await using (AsyncServiceScope shipScope = fixture.CreateScope())
        {
            IOrderingUnitOfWork uow = shipScope.ServiceProvider.GetRequiredService<IOrderingUnitOfWork>();
            var handler = shipScope.ServiceProvider.GetRequiredService<IIntegrationEventHandler<ShipmentCreatedIntegrationEvent>>();
            await using var tx = await uow.BeginTransactionAsync(ct);
            ShipmentCreatedIntegrationEvent shipEvt = new(
                Guid.CreateVersion7(),
                fixture.Clock.GetUtcNow(),
                shipmentId,
                subOrder.Id.Value,
                storeId,
                "bosta",
                "BOSTA-PG-01");
            await handler.HandleAsync(CreateContext(shipEvt, FulfillmentEventTypes.ShipmentCreated, shipmentId, shipEvt.OccurredAt), ct);
            await tx.CommitAsync(ct);
        }

        // 2. ShipmentDelivered -> Shipped -> Delivered + opens 14-day return window via TimeProvider
        fixture.Clock.Advance(TimeSpan.FromDays(1));
        DateTimeOffset deliveredAt = fixture.Clock.GetUtcNow();
        await using (AsyncServiceScope deliverScope = fixture.CreateScope())
        {
            IOrderingUnitOfWork uow = deliverScope.ServiceProvider.GetRequiredService<IOrderingUnitOfWork>();
            var handler = deliverScope.ServiceProvider.GetRequiredService<IIntegrationEventHandler<ShipmentDeliveredIntegrationEvent>>();
            await using var tx = await uow.BeginTransactionAsync(ct);
            ShipmentDeliveredIntegrationEvent deliverEvt = new(
                Guid.CreateVersion7(),
                deliveredAt,
                shipmentId,
                subOrder.Id.Value,
                "bosta",
                "BOSTA-PG-01",
                deliveredAt);
            await handler.HandleAsync(CreateContext(deliverEvt, FulfillmentEventTypes.ShipmentDelivered, shipmentId, deliveredAt), ct);
            await tx.CommitAsync(ct);
        }

        CloseReturnWindowsJob job = fixture.Services.GetRequiredService<CloseReturnWindowsJob>();

        // 3. Before 14d (Day 13): 0 closed
        fixture.Clock.Advance(TimeSpan.FromDays(13));
        CloseReturnWindowsJobResult beforeExpiry = await job.ExecuteAsync(ct);
        Assert.Equal(0, beforeExpiry.TotalClosed);

        // 4. At Day 14: 1 closed, transitions to Completed, stages ReturnWindowClosed & OrderCompleted
        fixture.Clock.Advance(TimeSpan.FromDays(1));
        CloseReturnWindowsJobResult afterExpiry = await job.ExecuteAsync(ct);
        Assert.Equal(1, afterExpiry.TotalClosed);

        // 5. Re-running immediately is idempotent
        CloseReturnWindowsJobResult replay = await job.ExecuteAsync(ct);
        Assert.Equal(0, replay.TotalClosed);

        await using (AsyncServiceScope verifyScope = fixture.CreateScope())
        {
            ISubOrderRepository subOrders = verifyScope.ServiceProvider.GetRequiredService<ISubOrderRepository>();
            SubOrder? reloaded = await subOrders.GetByIdAsync(subOrder.Id, ct);
            Assert.NotNull(reloaded);
            Assert.Equal(SubOrderStatus.Completed, reloaded.Status);
            Assert.Equal(deliveredAt.AddDays(14), reloaded.ReturnWindowClosesAt);
            Assert.NotNull(reloaded.CompletedAt);
        }

        IReadOnlyList<string> outboxTypes = await fixture.GetOutboxEventTypesAsync(ct);
        Assert.Contains(OrderingEventTypes.OrderShipped, outboxTypes);
        Assert.Contains(OrderingEventTypes.OrderDelivered, outboxTypes);
        Assert.Contains(OrderingEventTypes.ReturnWindowClosed, outboxTypes);
        Assert.Contains(OrderingEventTypes.OrderCompleted, outboxTypes);
    }

    private static SubOrder CreatePackedSubOrder(Guid buyerId, Guid storeId, TimeProvider clock)
    {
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
            buyerId,
            storeId,
            address,
            Money.FromMinorUnits(5_000, Currency.Egp).Value,
            [new OrderLineInput(storeId, Guid.CreateVersion7(), "SKU-RW-01", Quantity.CreatePositive(1).Value, snapshot)],
            clock).Value;
        Assert.True(subOrder.Confirm(clock).IsSuccess);
        Assert.True(subOrder.Pack(clock).IsSuccess);
        return subOrder;
    }

    private static ConsumeContext<T> CreateContext<T>(T message, string eventType, Guid aggregateId, DateTimeOffset occurredAt)
        where T : class =>
        new(
            Message: message,
            EventId: Guid.CreateVersion7(),
            EventType: eventType,
            Version: 1,
            OccurredAt: occurredAt,
            AggregateId: aggregateId.ToString("D"),
            AggregateVersion: 1,
            CorrelationId: null,
            CausationId: null,
            TraceParent: null,
            Attempt: 1,
            RetryCount: 0);
}
