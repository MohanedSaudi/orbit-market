using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Application.Abstractions;
using Orbit.Modules.Ordering.Domain.Carts;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Ordering.Infrastructure.Messaging;
using Orbit.Modules.Ordering.IntegrationTests.Fixtures;

namespace Orbit.Modules.Ordering.IntegrationTests;

[Collection(OrderingIntegrationSuite.Name)]
[Trait("Category", "Integration")]
public sealed class OnUserAnonymizedIntegrationTests(OrderingIntegrationFixture fixture)
{
    [Fact]
    public async Task OnUserAnonymized_ErasesBuyerShippingAddressPii_WhilePreservingLedgerAndOrderIds_AndLeavesOtherBuyersIntact()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        Guid targetBuyerId = Guid.CreateVersion7();
        Guid otherBuyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid targetPaymentIntentId = Guid.CreateVersion7();
        Guid targetShipmentId = Guid.CreateVersion7();

        OrderGroup targetGroup = CreateOrderGroup(
            targetBuyerId,
            "idem-target-1",
            targetPaymentIntentId,
            "Salma Youssef",
            "+201001112233",
            "25 Zamalek Nile St",
            "Apt 4B",
            "Cairo",
            "EG-C",
            "11211",
            fixture.Clock);

        SubOrder targetSubOrder = CreateSubOrder(
            targetGroup.Id,
            targetBuyerId,
            storeId,
            targetGroup.ShippingAddress,
            targetShipmentId,
            fixture.Clock);

        OrderGroup otherGroup = CreateOrderGroup(
            otherBuyerId,
            "idem-other-1",
            Guid.CreateVersion7(),
            "Omar Khaled",
            "+201099887766",
            "10 Sidi Gaber Rd",
            null,
            "Alexandria",
            "EG-ALX",
            "21523",
            fixture.Clock);

        SubOrder otherSubOrder = CreateSubOrder(
            otherGroup.Id,
            otherBuyerId,
            storeId,
            otherGroup.ShippingAddress,
            Guid.CreateVersion7(),
            fixture.Clock);

        await using (AsyncServiceScope seedScope = fixture.CreateScope())
        {
            IOrderingUnitOfWork uow = seedScope.ServiceProvider.GetRequiredService<IOrderingUnitOfWork>();
            IOrderGroupRepository groups = seedScope.ServiceProvider.GetRequiredService<IOrderGroupRepository>();
            ISubOrderRepository subOrders = seedScope.ServiceProvider.GetRequiredService<ISubOrderRepository>();

            await using var tx = await uow.BeginTransactionAsync(ct);
            await groups.AddAsync(targetGroup, ct);
            await groups.AddAsync(otherGroup, ct);
            await subOrders.AddRangeAsync([targetSubOrder, otherSubOrder], ct);
            await tx.CommitAsync(ct);
        }

        fixture.Clock.Advance(TimeSpan.FromDays(30));
        DateTimeOffset anonymizedAt = fixture.Clock.GetUtcNow();

        await using (AsyncServiceScope consumeScope = fixture.CreateScope())
        {
            IOrderingUnitOfWork uow = consumeScope.ServiceProvider.GetRequiredService<IOrderingUnitOfWork>();
            var handler = consumeScope.ServiceProvider.GetRequiredService<IIntegrationEventHandler<UserAnonymizedIntegrationEvent>>();

            await using var tx = await uow.BeginTransactionAsync(ct);
            UserAnonymizedIntegrationEvent evt = new(Guid.CreateVersion7(), anonymizedAt, targetBuyerId);
            await handler.HandleAsync(CreateContext(evt, "identity.user-anonymized", targetBuyerId, anonymizedAt), ct);
            await tx.CommitAsync(ct);
        }

        // Re-delivery is idempotent.
        await using (AsyncServiceScope replayScope = fixture.CreateScope())
        {
            IOrderingUnitOfWork uow = replayScope.ServiceProvider.GetRequiredService<IOrderingUnitOfWork>();
            var handler = replayScope.ServiceProvider.GetRequiredService<IIntegrationEventHandler<UserAnonymizedIntegrationEvent>>();

            await using var tx = await uow.BeginTransactionAsync(ct);
            UserAnonymizedIntegrationEvent evt = new(Guid.CreateVersion7(), anonymizedAt, targetBuyerId);
            await handler.HandleAsync(CreateContext(evt, "identity.user-anonymized", targetBuyerId, anonymizedAt), ct);
            await tx.CommitAsync(ct);
        }

        await using (AsyncServiceScope verifyScope = fixture.CreateScope())
        {
            IOrderGroupRepository groups = verifyScope.ServiceProvider.GetRequiredService<IOrderGroupRepository>();
            ISubOrderRepository subOrders = verifyScope.ServiceProvider.GetRequiredService<ISubOrderRepository>();

            OrderGroup? reloadedGroup = await groups.GetByIdAsync(targetGroup.Id, ct);
            Assert.NotNull(reloadedGroup);
            Assert.Equal("ANONYMIZED", reloadedGroup.ShippingAddress.RecipientName);
            Assert.Equal("ANONYMIZED", reloadedGroup.ShippingAddress.Phone);
            Assert.Equal("ANONYMIZED", reloadedGroup.ShippingAddress.Line1);
            Assert.Null(reloadedGroup.ShippingAddress.Line2);
            Assert.Equal("ANONYMIZED", reloadedGroup.ShippingAddress.City);
            Assert.Equal("ANON", reloadedGroup.ShippingAddress.GovernorateCode);
            Assert.Null(reloadedGroup.ShippingAddress.PostalCode);
            Assert.Equal("EG", reloadedGroup.ShippingAddress.CountryCode);
            Assert.Equal(targetBuyerId, reloadedGroup.BuyerId);
            Assert.Equal(targetPaymentIntentId, reloadedGroup.PaymentIntentId);

            SubOrder? reloadedSubOrder = await subOrders.GetByIdAsync(targetSubOrder.Id, ct);
            Assert.NotNull(reloadedSubOrder);
            Assert.Equal("ANONYMIZED", reloadedSubOrder.ShippingAddress.RecipientName);
            Assert.Equal("ANONYMIZED", reloadedSubOrder.ShippingAddress.Phone);
            Assert.Equal("ANONYMIZED", reloadedSubOrder.ShippingAddress.Line1);
            Assert.Null(reloadedSubOrder.ShippingAddress.Line2);
            Assert.Equal("ANONYMIZED", reloadedSubOrder.ShippingAddress.City);
            Assert.Equal("ANON", reloadedSubOrder.ShippingAddress.GovernorateCode);
            Assert.Null(reloadedSubOrder.ShippingAddress.PostalCode);
            Assert.Equal("EG", reloadedSubOrder.ShippingAddress.CountryCode);
            Assert.Equal(targetGroup.Id, reloadedSubOrder.OrderGroupId);
            Assert.Equal(targetBuyerId, reloadedSubOrder.BuyerId);
            Assert.Equal(storeId, reloadedSubOrder.StoreId);
            Assert.Equal(targetShipmentId, reloadedSubOrder.ShipmentId);
            Assert.Equal(15_000, reloadedSubOrder.Total.MinorUnits);
            Assert.Single(reloadedSubOrder.Lines);

            // Other buyer remains untouched.
            OrderGroup? reloadedOtherGroup = await groups.GetByIdAsync(otherGroup.Id, ct);
            Assert.NotNull(reloadedOtherGroup);
            Assert.Equal("Omar Khaled", reloadedOtherGroup.ShippingAddress.RecipientName);
            Assert.Equal("+201099887766", reloadedOtherGroup.ShippingAddress.Phone);

            SubOrder? reloadedOtherSubOrder = await subOrders.GetByIdAsync(otherSubOrder.Id, ct);
            Assert.NotNull(reloadedOtherSubOrder);
            Assert.Equal("Omar Khaled", reloadedOtherSubOrder.ShippingAddress.RecipientName);
            Assert.Equal("Alexandria", reloadedOtherSubOrder.ShippingAddress.City);
        }
    }

    [Fact]
    public void OrderingConsumers_WiresIdentityUserAnonymizedQueueAndRegistry()
    {
        using AsyncServiceScope scope = fixture.CreateScope();
        Assert.NotNull(scope.ServiceProvider.GetService<IIntegrationEventHandler<UserAnonymizedIntegrationEvent>>());

        IReadOnlyList<ConsumerQueueRegistration> queues = [.. scope.ServiceProvider.GetServices<ConsumerQueueRegistration>()];
        Assert.Contains(queues, q =>
            q.QueueName == OrderingConsumers.IdentityQueueName
            && q.PublisherModule == "identity"
            && q.RoutingKeys.Contains("identity.user-anonymized", StringComparer.Ordinal));

        IntegrationEventTypeRegistry registry = new();
        registry.RegisterOrderingConsumedEvents();
        Assert.True(registry.IsKnownEventType("identity.user-anonymized"));
    }

    private static OrderGroup CreateOrderGroup(
        Guid buyerId,
        string idempotencyKey,
        Guid paymentIntentId,
        string recipientName,
        string phone,
        string line1,
        string? line2,
        string city,
        string governorateCode,
        string? postalCode,
        TimeProvider clock)
    {
        Address address = Address.Create(recipientName, phone, line1, line2, city, governorateCode, postalCode, "EG").Value;
        OrderGroup group = OrderGroup.Start(
            buyerId,
            CartId.New(clock),
            address,
            idempotencyKey,
            Currency.Egp,
            clock).Value;
        Assert.True(group.RecordPricing(
            PriceSnapshotId.New(clock),
            Money.FromMinorUnits(15_000, Currency.Egp).Value,
            couponCode: null,
            clock).IsSuccess);
        Assert.True(group.RecordStockReserved([Guid.CreateVersion7()], clock).IsSuccess);
        Assert.True(group.RecordPaymentInitiated(paymentIntentId, clock).IsSuccess);
        group.ClearDomainEvents();
        return group;
    }

    private static SubOrder CreateSubOrder(
        OrderGroupId orderGroupId,
        Guid buyerId,
        Guid storeId,
        Address shippingAddress,
        Guid shipmentId,
        TimeProvider clock)
    {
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
            orderGroupId,
            buyerId,
            storeId,
            shippingAddress,
            Money.FromMinorUnits(5_000, Currency.Egp).Value,
            [new OrderLineInput(storeId, Guid.CreateVersion7(), "SKU-ANON-01", Quantity.CreatePositive(1).Value, snapshot)],
            clock).Value;
        Assert.True(subOrder.Confirm(clock).IsSuccess);
        Assert.True(subOrder.Pack(clock).IsSuccess);
        Assert.True(subOrder.MarkShipped(shipmentId, clock).IsSuccess);
        subOrder.ClearDomainEvents();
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
