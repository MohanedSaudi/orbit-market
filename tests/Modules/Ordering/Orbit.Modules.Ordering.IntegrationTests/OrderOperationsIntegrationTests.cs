using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Application.Orders;
using Orbit.Modules.Ordering.Application.Orders.ConfirmSubOrder;
using Orbit.Modules.Ordering.Application.Orders.GetOrderTimeline;
using Orbit.Modules.Ordering.Application.Orders.ListBuyerOrders;
using Orbit.Modules.Ordering.Application.Orders.ListVendorPickList;
using Orbit.Modules.Ordering.Application.Orders.PackSubOrder;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Ordering.IntegrationTests.Fixtures;

namespace Orbit.Modules.Ordering.IntegrationTests;

[Collection(OrderingIntegrationSuite.Name)]
[Trait("Category", "Integration")]
public sealed class OrderOperationsIntegrationTests(OrderingIntegrationFixture fixture)
{
    [Fact]
    public async Task ConfirmPackPickListBuyerOrdersAndTimeline_PersistAndQueryViaDapperWithStrictStoreScoping()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        Guid buyerA = Guid.CreateVersion7();
        Guid buyerB = Guid.CreateVersion7();
        Guid storeA = Guid.CreateVersion7();
        Guid storeB = Guid.CreateVersion7();
        Guid packerA = Guid.CreateVersion7();
        Guid packerB = Guid.CreateVersion7();

        fixture.VendorsApi.AddMember(storeA, packerA);
        fixture.VendorsApi.AddMember(storeB, packerB);

        // Seed 3 sub-orders directly through repository + UoW: 2 for Store A (Buyer A), 1 for Store B (Buyer B)
        SubOrder storeAFirst = CreatePlacedSubOrder(buyerA, storeA, fixture.Clock, "SKU-A-OLD");
        fixture.Clock.Advance(TimeSpan.FromMinutes(10));
        SubOrder storeASecond = CreatePlacedSubOrder(buyerA, storeA, fixture.Clock, "SKU-A-NEW");
        SubOrder storeBOrder = CreatePlacedSubOrder(buyerB, storeB, fixture.Clock, "SKU-B-ONLY");

        await using (AsyncServiceScope seedScope = fixture.CreateScope())
        {
            var uow = seedScope.ServiceProvider.GetRequiredService<Application.Abstractions.IOrderingUnitOfWork>();
            var subOrders = seedScope.ServiceProvider.GetRequiredService<ISubOrderRepository>();
            await using var tx = await uow.BeginTransactionAsync(ct);
            await subOrders.AddRangeAsync([storeAFirst, storeASecond, storeBOrder], ct);
            await tx.CommitAsync(ct);
        }

        // Confirm storeAFirst at T+20, storeBOrder at T+25, storeASecond at T+30
        await using (AsyncServiceScope scope = fixture.CreateScope())
        {
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

            fixture.Clock.Advance(TimeSpan.FromMinutes(10)); // T+20
            Result<SubOrderTransitionResponse> crossDenied = await dispatcher.SendAsync(
                new ConfirmSubOrderCommand(storeAFirst.Id.Value, packerB),
                ct);
            Assert.True(crossDenied.IsFailure);
            Assert.Equal(ErrorType.Forbidden, crossDenied.Error.Type);

            Result<SubOrderTransitionResponse> c1 = await dispatcher.SendAsync(
                new ConfirmSubOrderCommand(storeAFirst.Id.Value, packerA),
                ct);
            Assert.True(c1.IsSuccess);

            fixture.Clock.Advance(TimeSpan.FromMinutes(5)); // T+25
            Result<SubOrderTransitionResponse> cB = await dispatcher.SendAsync(
                new ConfirmSubOrderCommand(storeBOrder.Id.Value, packerB),
                ct);
            Assert.True(cB.IsSuccess);

            fixture.Clock.Advance(TimeSpan.FromMinutes(5)); // T+30
            Result<SubOrderTransitionResponse> c2 = await dispatcher.SendAsync(
                new ConfirmSubOrderCommand(storeASecond.Id.Value, packerA),
                ct);
            Assert.True(c2.IsSuccess);

            // Pick list for Store A: ONLY Store A's confirmed lines, oldest first (storeAFirst before storeASecond)
            Result<ListVendorPickListResponse> pickA = await dispatcher.SendAsync(
                new ListVendorPickListQuery(storeA, packerA, IsAdmin: false),
                ct);
            Assert.True(pickA.IsSuccess);
            Assert.Equal(2, pickA.Value.Lines.Count);
            Assert.Equal(storeAFirst.Id.Value, pickA.Value.Lines[0].SubOrderId);
            Assert.Equal("SKU-A-OLD", pickA.Value.Lines[0].SkuCode);
            Assert.Equal(storeASecond.Id.Value, pickA.Value.Lines[1].SubOrderId);
            Assert.Equal("SKU-A-NEW", pickA.Value.Lines[1].SkuCode);
            Assert.All(pickA.Value.Lines, l => Assert.NotEqual(storeBOrder.Id.Value, l.SubOrderId));

            // Pack storeAFirst -> disappears from Store A pick list & stages OrderPacked outbox event
            fixture.Clock.Advance(TimeSpan.FromMinutes(5)); // T+35
            Result<SubOrderTransitionResponse> packed = await dispatcher.SendAsync(
                new PackSubOrderCommand(storeAFirst.Id.Value, packerA),
                ct);
            Assert.True(packed.IsSuccess);
            Assert.Equal("Packed", packed.Value.Status);

            Result<ListVendorPickListResponse> pickAAfterPack = await dispatcher.SendAsync(
                new ListVendorPickListQuery(storeA, packerA, IsAdmin: false),
                ct);
            Assert.True(pickAAfterPack.IsSuccess);
            VendorPickListLine remaining = Assert.Single(pickAAfterPack.Value.Lines);
            Assert.Equal(storeASecond.Id.Value, remaining.SubOrderId);

            // Buyer A lists orders -> only Buyer A's 2 orders (newest first); Buyer B sees only Buyer B's 1 order
            Result<ListBuyerOrdersResponse> buyerAOrders = await dispatcher.SendAsync(
                new ListBuyerOrdersQuery(buyerA),
                ct);
            Assert.True(buyerAOrders.IsSuccess);
            Assert.Equal(2, buyerAOrders.Value.Orders.Count);
            Assert.Equal(storeASecond.Id.Value, buyerAOrders.Value.Orders[0].SubOrderId);
            Assert.Equal(storeAFirst.Id.Value, buyerAOrders.Value.Orders[1].SubOrderId);
            Assert.Equal(1, buyerAOrders.Value.Orders[1].ActiveLineCount);

            Result<ListBuyerOrdersResponse> buyerBOrders = await dispatcher.SendAsync(
                new ListBuyerOrdersQuery(buyerB),
                ct);
            Assert.True(buyerBOrders.IsSuccess);
            BuyerOrderSummary onlyB = Assert.Single(buyerBOrders.Value.Orders);
            Assert.Equal(storeBOrder.Id.Value, onlyB.SubOrderId);

            // Timeline for storeAFirst shows Placed -> Confirmed -> Packed for buyerA, Forbidden for buyerB
            Result<GetOrderTimelineResponse> timelineA = await dispatcher.SendAsync(
                new GetOrderTimelineQuery(storeAFirst.Id.Value, buyerA, IsAdmin: false),
                ct);
            Assert.True(timelineA.IsSuccess);
            Assert.Equal(["Placed", "Confirmed", "Packed"], timelineA.Value.Entries.Select(e => e.Milestone).ToArray());

            Result<GetOrderTimelineResponse> timelineDenied = await dispatcher.SendAsync(
                new GetOrderTimelineQuery(storeAFirst.Id.Value, buyerB, IsAdmin: false),
                ct);
            Assert.True(timelineDenied.IsFailure);
            Assert.Equal(ErrorType.Forbidden, timelineDenied.Error.Type);
        }

        // Verify transactional outbox staged OrderConfirmed and OrderPacked integration events
        IReadOnlyList<string> outboxTypes = await fixture.GetOutboxEventTypesAsync(ct);
        Assert.Equal(3, outboxTypes.Count(t => t == OrderingEventTypes.OrderConfirmed));
        Assert.Equal(1, outboxTypes.Count(t => t == OrderingEventTypes.OrderPacked));
    }

    private static SubOrder CreatePlacedSubOrder(
        Guid buyerId,
        Guid storeId,
        TimeProvider clock,
        string skuCode)
    {
        Address address = Address.Create(
            "Nadia Adel",
            "+201001234567",
            "5 Dokki St",
            null,
            "Giza",
            "EG-GZ",
            "12311",
            "EG").Value;
        Quantity qty = Quantity.CreatePositive(2).Value;
        Money shippingFee = Money.FromMinorUnits(5_000, Currency.Egp).Value;
        Money unit = Money.FromMinorUnits(12_000, Currency.Egp).Value;
        Money tax = Money.FromMinorUnits(2_947, Currency.Egp).Value;
        PriceSnapshot snap = PriceSnapshot.Create(
            unit,
            qty,
            Money.Zero(Currency.Egp),
            0.14m,
            tax,
            0.10m,
            clock.GetUtcNow()).Value;

        return SubOrder.Place(
            OrderGroupId.New(clock),
            buyerId,
            storeId,
            address,
            shippingFee,
            [new OrderLineInput(storeId, Guid.CreateVersion7(), skuCode, qty, snap)],
            clock).Value;
    }
}
