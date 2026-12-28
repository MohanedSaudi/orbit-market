using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Application.Abstractions;
using Orbit.Modules.Ordering.Application.Returns;
using Orbit.Modules.Ordering.Application.Returns.ApproveReturn;
using Orbit.Modules.Ordering.Application.Returns.CompleteReturn;
using Orbit.Modules.Ordering.Application.Returns.GetReturn;
using Orbit.Modules.Ordering.Application.Returns.ListVendorReturns;
using Orbit.Modules.Ordering.Application.Returns.RejectReturn;
using Orbit.Modules.Ordering.Application.Returns.RequestReturn;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Ordering.Domain.Returns;
using Orbit.Modules.Ordering.IntegrationTests.Fixtures;

namespace Orbit.Modules.Ordering.IntegrationTests;

[Collection(OrderingIntegrationSuite.Name)]
[Trait("Category", "Integration")]
public sealed class ReturnLifecycleIntegrationTests(OrderingIntegrationFixture fixture)
{
    [Fact]
    public async Task RequestApproveCompleteReturn_PersistsOutboxEventsAndEnforcesSingleReturnCompleted()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid vendorMemberId = Guid.CreateVersion7();
        fixture.VendorsApi.AddMember(storeId, vendorMemberId);

        SubOrder subOrder = await SeedDeliveredSubOrderAsync(buyerId, storeId, ct);

        await using AsyncServiceScope scope = fixture.CreateScope();
        IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

        // Day 5: buyer requests return inside 14-day window
        fixture.Clock.Advance(TimeSpan.FromDays(5));
        Result<ReturnRequestResponse> requested = await dispatcher.SendAsync(
            new RequestReturnCommand(
                subOrder.Id.Value,
                buyerId,
                IsAdmin: false,
                "Defective",
                "Device fails to power on",
                ["https://cdn.orbit.test/returns/photo-1.jpg"]),
            ct);
        Assert.True(requested.IsSuccess);
        Guid returnId = requested.Value.ReturnRequestId;

        // Second request while active must fail
        Result<ReturnRequestResponse> duplicateReq = await dispatcher.SendAsync(
            new RequestReturnCommand(subOrder.Id.Value, buyerId, IsAdmin: false, "Defective", null, null),
            ct);
        Assert.True(duplicateReq.IsFailure);
        Assert.Equal(ErrorType.Conflict, duplicateReq.Error.Type);

        // Vendor approves
        fixture.Clock.Advance(TimeSpan.FromHours(3));
        Result<ReturnRequestResponse> approved = await dispatcher.SendAsync(
            new ApproveReturnCommand(returnId, vendorMemberId, IsAdmin: false),
            ct);
        Assert.True(approved.IsSuccess);
        Assert.Equal("Approved", approved.Value.Status);

        // Vendor completes after return shipment is received (server-computed refund)
        fixture.Clock.Advance(TimeSpan.FromDays(2));
        fixture.FulfillmentApi.MarkReturnReceived(subOrder.Id.Value, storeId, fixture.Clock.GetUtcNow());
        Result<ReturnRequestResponse> completed = await dispatcher.SendAsync(
            new CompleteReturnCommand(returnId, vendorMemberId, IsAdmin: false, "Confirmed hardware defect"),
            ct);
        Assert.True(completed.IsSuccess);
        Assert.Equal("Completed", completed.Value.Status);
        Assert.Equal(subOrder.Total.MinorUnits, completed.Value.RefundMinorUnits);

        // Retry CompleteReturn -> Conflict and NO duplicate ReturnCompleted outbox message
        Result<ReturnRequestResponse> secondComplete = await dispatcher.SendAsync(
            new CompleteReturnCommand(returnId, vendorMemberId, IsAdmin: false, "Retry"),
            ct);
        Assert.True(secondComplete.IsFailure);
        Assert.Equal(ReturnErrors.AlreadyCompleted, secondComplete.Error);

        // Verify Dapper queries
        Result<ReturnRequestResponse> fetched = await dispatcher.SendAsync(
            new GetReturnQuery(returnId, buyerId, IsAdmin: false),
            ct);
        Assert.True(fetched.IsSuccess);
        Assert.Equal("Completed", fetched.Value.Status);
        Assert.Equal(["https://cdn.orbit.test/returns/photo-1.jpg"], fetched.Value.PhotoUrls);

        Result<ListVendorReturnsResponse> vendorList = await dispatcher.SendAsync(
            new ListVendorReturnsQuery(storeId, vendorMemberId, IsAdmin: false, "Completed"),
            ct);
        Assert.True(vendorList.IsSuccess);
        Assert.Single(vendorList.Value.Returns);

        // Verify outbox contains exactly one of each return event
        IReadOnlyList<string> outboxTypes = await fixture.GetOutboxEventTypesAsync(ct);
        Assert.Single(outboxTypes, t => t == OrderingEventTypes.ReturnRequested);
        Assert.Single(outboxTypes, t => t == OrderingEventTypes.ReturnApproved);
        Assert.Single(outboxTypes, t => t == OrderingEventTypes.ReturnCompleted);
    }

    [Fact]
    public async Task RejectReturn_RevertsSubOrderToDelivered_AndClosedWindowExplainsDeadline()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid vendorMemberId = Guid.CreateVersion7();
        fixture.VendorsApi.AddMember(storeId, vendorMemberId);

        SubOrder subOrder = await SeedDeliveredSubOrderAsync(buyerId, storeId, ct);
        DateTimeOffset expectedDeadline = subOrder.ReturnWindowClosesAt!.Value;

        await using AsyncServiceScope scope = fixture.CreateScope();
        IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

        // Day 2: request and reject
        fixture.Clock.Advance(TimeSpan.FromDays(2));
        Result<ReturnRequestResponse> firstReq = await dispatcher.SendAsync(
            new RequestReturnCommand(subOrder.Id.Value, buyerId, IsAdmin: false, "WrongItem", null, null),
            ct);
        Assert.True(firstReq.IsSuccess);

        Result<ReturnRequestResponse> rejected = await dispatcher.SendAsync(
            new RejectReturnCommand(
                firstReq.Value.ReturnRequestId,
                vendorMemberId,
                IsAdmin: false,
                "Missing unboxing photo"),
            ct);
        Assert.True(rejected.IsSuccess);
        Assert.Equal("Rejected", rejected.Value.Status);

        // Verify SubOrder reverted to Delivered in PostgreSQL
        await using (AsyncServiceScope verifyScope = fixture.CreateScope())
        {
            ISubOrderRepository repo = verifyScope.ServiceProvider.GetRequiredService<ISubOrderRepository>();
            SubOrder? reloaded = await repo.GetByIdAsync(subOrder.Id, ct);
            Assert.NotNull(reloaded);
            Assert.Equal(SubOrderStatus.Delivered, reloaded.Status);
        }

        // Day 15: window has now closed -> Conflict explaining deadline
        fixture.Clock.Advance(TimeSpan.FromDays(13));
        Result<ReturnRequestResponse> afterWindow = await dispatcher.SendAsync(
            new RequestReturnCommand(subOrder.Id.Value, buyerId, IsAdmin: false, "WrongItem", "Second try", null),
            ct);
        Assert.True(afterWindow.IsFailure);
        Assert.Equal(ReturnErrors.ReturnWindowClosedCode, afterWindow.Error.Code);
        Assert.Contains(expectedDeadline.ToUniversalTime().ToString("O"), afterWindow.Error.Description, StringComparison.Ordinal);

        IReadOnlyList<string> outboxTypes = await fixture.GetOutboxEventTypesAsync(ct);
        Assert.Single(outboxTypes, t => t == OrderingEventTypes.ReturnRequested);
        Assert.Single(outboxTypes, t => t == OrderingEventTypes.ReturnRejected);
    }

    private async Task<SubOrder> SeedDeliveredSubOrderAsync(Guid buyerId, Guid storeId, CancellationToken ct)
    {
        Address address = Address.Create("Ahmed", "+201001234567", "15 Tahrir St", null, "Cairo", "EG-C", "11511", "EG").Value;
        Money shipping = Money.FromMinorUnits(5_000, Currency.Egp).Value;
        Money unit = Money.FromMinorUnits(10_000, Currency.Egp).Value;
        Quantity qty = Quantity.CreatePositive(1).Value;
        PriceSnapshot snapshot = PriceSnapshot.Create(
            unit,
            qty,
            Money.Zero(Currency.Egp),
            0.14m,
            Money.FromMinorUnits(1_228, Currency.Egp).Value,
            0.10m,
            fixture.Clock.GetUtcNow()).Value;

        SubOrder subOrder = SubOrder.Place(
            OrderGroupId.New(fixture.Clock),
            buyerId,
            storeId,
            address,
            shipping,
            [new OrderLineInput(storeId, Guid.CreateVersion7(), "SKU-RET", qty, snapshot)],
            fixture.Clock).Value;

        Assert.True(subOrder.Confirm(fixture.Clock).IsSuccess);
        Assert.True(subOrder.Pack(fixture.Clock).IsSuccess);
        Assert.True(subOrder.MarkShipped(Guid.CreateVersion7(), fixture.Clock).IsSuccess);
        Assert.True(subOrder.MarkDelivered(fixture.Clock).IsSuccess);
        subOrder.ClearDomainEvents();

        await using AsyncServiceScope seedScope = fixture.CreateScope();
        IOrderingUnitOfWork uow = seedScope.ServiceProvider.GetRequiredService<IOrderingUnitOfWork>();
        ISubOrderRepository subOrders = seedScope.ServiceProvider.GetRequiredService<ISubOrderRepository>();
        await using var tx = await uow.BeginTransactionAsync(ct);
        await subOrders.AddRangeAsync([subOrder], ct);
        await tx.CommitAsync(ct);

        return subOrder;
    }
}
