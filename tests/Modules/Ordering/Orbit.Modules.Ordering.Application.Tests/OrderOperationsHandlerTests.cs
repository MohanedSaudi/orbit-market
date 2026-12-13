using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Application.Orders;
using Orbit.Modules.Ordering.Application.Orders.CancelOrder;
using Orbit.Modules.Ordering.Application.Orders.CancelOrderLine;
using Orbit.Modules.Ordering.Application.Orders.ConfirmSubOrder;
using Orbit.Modules.Ordering.Application.Orders.GetOrderTimeline;
using Orbit.Modules.Ordering.Application.Orders.ListBuyerOrders;
using Orbit.Modules.Ordering.Application.Orders.ListVendorPickList;
using Orbit.Modules.Ordering.Application.Orders.PackSubOrder;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Ordering.Domain.Orders.Events;

namespace Orbit.Modules.Ordering.Application.Tests;

public sealed class OrderOperationsHandlerTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ConfirmSubOrder_WhenStoreMember_TransitionsToConfirmedAndRaisesDomainEvent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(BaseTime);
        var repo = new FakeSubOrderRepository();
        var vendors = new FakeVendorsStoreGateway();
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid memberId = Guid.CreateVersion7();

        SubOrder subOrder = CreatePlacedSubOrder(buyerId, storeId, clock);
        repo.Items.Add(subOrder);
        vendors.AddMember(storeId, memberId);
        clock.Advance(TimeSpan.FromMinutes(15));

        var handler = new ConfirmSubOrderCommandHandler(
            repo,
            vendors,
            clock,
            NullLogger<ConfirmSubOrderCommandHandler>.Instance);

        Result<SubOrderTransitionResponse> result = await handler.HandleAsync(
            new ConfirmSubOrderCommand(subOrder.Id.Value, memberId),
            ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(SubOrderStatus.Confirmed, subOrder.Status);
        Assert.Equal(clock.GetUtcNow(), subOrder.ConfirmedAt);
        Assert.Equal("Confirmed", result.Value.Status);
        Assert.Equal(clock.GetUtcNow(), result.Value.OccurredAt);
        Assert.Contains(subOrder.DomainEvents, e => e is OrderConfirmedDomainEvent);
    }

    [Fact]
    public async Task ConfirmSubOrder_WhenNotStoreMemberOrGatewayDown_DeniesWithoutMutatingSubOrder()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(BaseTime);
        var repo = new FakeSubOrderRepository();
        var vendors = new FakeVendorsStoreGateway();
        Guid storeA = Guid.CreateVersion7();
        Guid storeB = Guid.CreateVersion7();
        Guid otherStoreMember = Guid.CreateVersion7();

        SubOrder subOrder = CreatePlacedSubOrder(Guid.CreateVersion7(), storeA, clock);
        repo.Items.Add(subOrder);
        vendors.AddMember(storeB, otherStoreMember);

        var handler = new ConfirmSubOrderCommandHandler(
            repo,
            vendors,
            clock,
            NullLogger<ConfirmSubOrderCommandHandler>.Instance);

        Result<SubOrderTransitionResponse> forbidden = await handler.HandleAsync(
            new ConfirmSubOrderCommand(subOrder.Id.Value, otherStoreMember),
            ct);

        Assert.True(forbidden.IsFailure);
        Assert.Equal(ErrorType.Forbidden, forbidden.Error.Type);
        Assert.Equal(SubOrderStatus.Placed, subOrder.Status);

        vendors.Failure = OrderUseCaseErrors.VendorsGatewayUnavailable;
        Result<SubOrderTransitionResponse> failedClosed = await handler.HandleAsync(
            new ConfirmSubOrderCommand(subOrder.Id.Value, otherStoreMember),
            ct);

        Assert.True(failedClosed.IsFailure);
        Assert.Equal(OrderUseCaseErrors.VendorsGatewayUnavailable.Code, failedClosed.Error.Code);
        Assert.Equal(SubOrderStatus.Placed, subOrder.Status);
    }

    [Fact]
    public async Task ConfirmSubOrder_WhenMissingOrInvalidState_ReturnsNotFoundOrConflict()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(BaseTime);
        var repo = new FakeSubOrderRepository();
        var vendors = new FakeVendorsStoreGateway();
        Guid storeId = Guid.CreateVersion7();
        Guid memberId = Guid.CreateVersion7();
        vendors.AddMember(storeId, memberId);

        var handler = new ConfirmSubOrderCommandHandler(
            repo,
            vendors,
            clock,
            NullLogger<ConfirmSubOrderCommandHandler>.Instance);

        Result<SubOrderTransitionResponse> missing = await handler.HandleAsync(
            new ConfirmSubOrderCommand(Guid.CreateVersion7(), memberId),
            ct);
        Assert.True(missing.IsFailure);
        Assert.Equal(ErrorType.NotFound, missing.Error.Type);

        SubOrder confirmed = CreatePlacedSubOrder(Guid.CreateVersion7(), storeId, clock);
        Assert.True(confirmed.Confirm(clock).IsSuccess);
        repo.Items.Add(confirmed);

        Result<SubOrderTransitionResponse> duplicate = await handler.HandleAsync(
            new ConfirmSubOrderCommand(confirmed.Id.Value, memberId),
            ct);
        Assert.True(duplicate.IsFailure);
        Assert.Equal(ErrorType.Conflict, duplicate.Error.Type);
    }

    [Fact]
    public async Task PackSubOrder_RequiresConfirmedStateAndStrictStoreMembership()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(BaseTime);
        var repo = new FakeSubOrderRepository();
        var vendors = new FakeVendorsStoreGateway();
        Guid storeId = Guid.CreateVersion7();
        Guid memberId = Guid.CreateVersion7();
        Guid outsiderId = Guid.CreateVersion7();
        vendors.AddMember(storeId, memberId);

        SubOrder subOrder = CreatePlacedSubOrder(Guid.CreateVersion7(), storeId, clock);
        repo.Items.Add(subOrder);

        var handler = new PackSubOrderCommandHandler(
            repo,
            vendors,
            clock,
            NullLogger<PackSubOrderCommandHandler>.Instance);

        // Placed -> Packed must fail with 409 Conflict
        Result<SubOrderTransitionResponse> beforeConfirm = await handler.HandleAsync(
            new PackSubOrderCommand(subOrder.Id.Value, memberId),
            ct);
        Assert.True(beforeConfirm.IsFailure);
        Assert.Equal(ErrorType.Conflict, beforeConfirm.Error.Type);

        Assert.True(subOrder.Confirm(clock).IsSuccess);
        clock.Advance(TimeSpan.FromMinutes(10));

        // Non-member cannot pack
        Result<SubOrderTransitionResponse> outsider = await handler.HandleAsync(
            new PackSubOrderCommand(subOrder.Id.Value, outsiderId),
            ct);
        Assert.True(outsider.IsFailure);
        Assert.Equal(ErrorType.Forbidden, outsider.Error.Type);
        Assert.Equal(SubOrderStatus.Confirmed, subOrder.Status);

        // Active store member succeeds and emits OrderPackedDomainEvent
        Result<SubOrderTransitionResponse> packed = await handler.HandleAsync(
            new PackSubOrderCommand(subOrder.Id.Value, memberId),
            ct);
        Assert.True(packed.IsSuccess);
        Assert.Equal(SubOrderStatus.Packed, subOrder.Status);
        Assert.Equal("Packed", packed.Value.Status);
        Assert.Contains(subOrder.DomainEvents, e => e is OrderPackedDomainEvent);
    }

    [Fact]
    public async Task ListVendorPickList_ReturnsOnlyCallerStoreConfirmedActiveLinesOldestFirst_AndBlocksNonMembers()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(BaseTime);
        var repo = new FakeSubOrderRepository();
        var readRepo = new FakeOrderReadRepository(repo);
        var vendors = new FakeVendorsStoreGateway();

        Guid storeA = Guid.CreateVersion7();
        Guid storeB = Guid.CreateVersion7();
        Guid packerA = Guid.CreateVersion7();
        Guid packerB = Guid.CreateVersion7();
        vendors.AddMember(storeA, packerA);
        vendors.AddMember(storeB, packerB);

        // Older confirmed order for Store A (confirmed at T+10)
        SubOrder olderA = CreatePlacedSubOrder(Guid.CreateVersion7(), storeA, clock, "SKU-OLD-1", "SKU-OLD-CANCELLED");
        // Newer confirmed order for Store A (confirmed at T+25)
        clock.Advance(TimeSpan.FromMinutes(5));
        SubOrder newerA = CreatePlacedSubOrder(Guid.CreateVersion7(), storeA, clock, "SKU-NEW-1");
        // Placed (unconfirmed) order for Store A -> must NOT appear
        SubOrder unconfirmedA = CreatePlacedSubOrder(Guid.CreateVersion7(), storeA, clock, "SKU-PLACED");
        // Confirmed order for Store B -> must NOT appear for Store A
        SubOrder confirmedB = CreatePlacedSubOrder(Guid.CreateVersion7(), storeB, clock, "SKU-STORE-B");

        clock.Advance(TimeSpan.FromMinutes(5)); // T+10
        Assert.True(olderA.Confirm(clock).IsSuccess);
        Assert.True(olderA.CancelLine(olderA.Lines[1].Id, "Out of stock", clock).IsSuccess);
        Assert.True(confirmedB.Confirm(clock).IsSuccess);

        clock.Advance(TimeSpan.FromMinutes(15)); // T+25
        Assert.True(newerA.Confirm(clock).IsSuccess);

        repo.Items.AddRange([newerA, confirmedB, unconfirmedA, olderA]);

        var handler = new ListVendorPickListQueryHandler(readRepo, vendors, NullLogger<ListVendorPickListQueryHandler>.Instance);

        // Packer B asking for Store A -> 403 Forbidden
        Result<ListVendorPickListResponse> forbidden = await handler.HandleAsync(
            new ListVendorPickListQuery(storeA, packerB, IsAdmin: false),
            ct);
        Assert.True(forbidden.IsFailure);
        Assert.Equal(ErrorType.Forbidden, forbidden.Error.Type);

        // Packer A asking for Store A -> only Store A's confirmed non-cancelled lines, oldest first
        Result<ListVendorPickListResponse> pickList = await handler.HandleAsync(
            new ListVendorPickListQuery(storeA, packerA, IsAdmin: false),
            ct);
        Assert.True(pickList.IsSuccess);
        Assert.Equal(storeA, pickList.Value.StoreId);
        Assert.Equal(2, pickList.Value.Lines.Count);
        Assert.Equal(olderA.Id.Value, pickList.Value.Lines[0].SubOrderId);
        Assert.Equal("SKU-OLD-1", pickList.Value.Lines[0].SkuCode);
        Assert.Equal(newerA.Id.Value, pickList.Value.Lines[1].SubOrderId);
        Assert.Equal("SKU-NEW-1", pickList.Value.Lines[1].SkuCode);
    }

    [Fact]
    public async Task ListBuyerOrders_ReturnsOnlyBuyersOwnOrders_WithOptionalStatusFilter()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(BaseTime);
        var repo = new FakeSubOrderRepository();
        var readRepo = new FakeOrderReadRepository(repo);

        Guid buyerA = Guid.CreateVersion7();
        Guid buyerB = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();

        SubOrder orderA1 = CreatePlacedSubOrder(buyerA, storeId, clock, "SKU-A1");
        clock.Advance(TimeSpan.FromMinutes(10));
        SubOrder orderA2 = CreatePlacedSubOrder(buyerA, storeId, clock, "SKU-A2");
        Assert.True(orderA2.Confirm(clock).IsSuccess);
        SubOrder orderB1 = CreatePlacedSubOrder(buyerB, storeId, clock, "SKU-B1");

        repo.Items.AddRange([orderA1, orderA2, orderB1]);

        var handler = new ListBuyerOrdersQueryHandler(readRepo);

        Result<ListBuyerOrdersResponse> allA = await handler.HandleAsync(new ListBuyerOrdersQuery(buyerA), ct);
        Assert.True(allA.IsSuccess);
        Assert.Equal(2, allA.Value.Orders.Count);
        Assert.Equal(orderA2.Id.Value, allA.Value.Orders[0].SubOrderId); // newest first
        Assert.Equal(orderA1.Id.Value, allA.Value.Orders[1].SubOrderId);

        Result<ListBuyerOrdersResponse> confirmedA = await handler.HandleAsync(
            new ListBuyerOrdersQuery(buyerA, Status: "confirmed"),
            ct);
        Assert.True(confirmedA.IsSuccess);
        BuyerOrderSummary single = Assert.Single(confirmedA.Value.Orders);
        Assert.Equal(orderA2.Id.Value, single.SubOrderId);
        Assert.Equal("Confirmed", single.Status);
    }

    [Fact]
    public async Task GetOrderTimeline_AllowsOwningBuyerStoreMemberAndAdmin_DeniesOutsider_AndReturnsChronologicalMilestones()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(BaseTime);
        var repo = new FakeSubOrderRepository();
        var readRepo = new FakeOrderReadRepository(repo);
        var vendors = new FakeVendorsStoreGateway();

        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid vendorMemberId = Guid.CreateVersion7();
        Guid strangerId = Guid.CreateVersion7();
        Guid adminId = Guid.CreateVersion7();
        vendors.AddMember(storeId, vendorMemberId);

        SubOrder subOrder = CreatePlacedSubOrder(buyerId, storeId, clock);
        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.True(subOrder.Confirm(clock).IsSuccess);
        clock.Advance(TimeSpan.FromMinutes(10));
        Assert.True(subOrder.Pack(clock).IsSuccess);
        repo.Items.Add(subOrder);

        var handler = new GetOrderTimelineQueryHandler(readRepo, vendors, NullLogger<GetOrderTimelineQueryHandler>.Instance);

        Result<GetOrderTimelineResponse> buyerRes = await handler.HandleAsync(
            new GetOrderTimelineQuery(subOrder.Id.Value, buyerId, IsAdmin: false),
            ct);
        Assert.True(buyerRes.IsSuccess);
        Assert.Equal("Packed", buyerRes.Value.CurrentStatus);
        Assert.Equal(["Placed", "Confirmed", "Packed"], buyerRes.Value.Entries.Select(e => e.Milestone).ToArray());

        Result<GetOrderTimelineResponse> vendorRes = await handler.HandleAsync(
            new GetOrderTimelineQuery(subOrder.Id.Value, vendorMemberId, IsAdmin: false),
            ct);
        Assert.True(vendorRes.IsSuccess);

        Result<GetOrderTimelineResponse> adminRes = await handler.HandleAsync(
            new GetOrderTimelineQuery(subOrder.Id.Value, adminId, IsAdmin: true),
            ct);
        Assert.True(adminRes.IsSuccess);

        Result<GetOrderTimelineResponse> strangerRes = await handler.HandleAsync(
            new GetOrderTimelineQuery(subOrder.Id.Value, strangerId, IsAdmin: false),
            ct);
        Assert.True(strangerRes.IsFailure);
        Assert.Equal(ErrorType.Forbidden, strangerRes.Error.Type);
    }

    [Theory]
    [InlineData("Placed")]
    [InlineData("Confirmed")]
    [InlineData("Packed")]
    public async Task CancelOrder_FromPreShipmentStates_CancelsSubOrderAndRaisesOrderCancelledEvent(
        string initialStatus)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(BaseTime);
        var repo = new FakeSubOrderRepository();
        var vendors = new FakeVendorsStoreGateway();
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();

        SubOrder subOrder = CreatePlacedSubOrder(buyerId, storeId, clock, "SKU-CANCEL-1");
        if (initialStatus is "Confirmed" or "Packed")
        {
            Assert.True(subOrder.Confirm(clock).IsSuccess);
        }

        if (initialStatus == "Packed")
        {
            Assert.True(subOrder.Pack(clock).IsSuccess);
        }

        repo.Items.Add(subOrder);
        clock.Advance(TimeSpan.FromMinutes(12));

        var handler = new CancelOrderCommandHandler(
            repo,
            vendors,
            clock,
            NullLogger<CancelOrderCommandHandler>.Instance);

        Result<CancelOrderResponse> result = await handler.HandleAsync(
            new CancelOrderCommand(subOrder.Id.Value, buyerId, IsAdmin: false, "Changed my mind"),
            ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(SubOrderStatus.Cancelled, subOrder.Status);
        Assert.Equal("Cancelled", result.Value.Status);
        Assert.Equal(subOrder.Total.MinorUnits, result.Value.RefundableMinorUnits);
        Assert.Equal("EGP", result.Value.CurrencyCode);
        Assert.Equal("Changed my mind", result.Value.Reason);
        Assert.Equal(clock.GetUtcNow(), result.Value.CancelledAt);
        OrderCancelledDomainEvent cancelledEvent = Assert.Single(subOrder.DomainEvents.OfType<OrderCancelledDomainEvent>());
        Assert.Equal(subOrder.Id, cancelledEvent.SubOrderId);
        Assert.Equal(subOrder.Total, cancelledEvent.RefundableAmount);
    }

    [Fact]
    public async Task CancelOrder_AllowsStoreMemberAndAdmin_AndDeniesOutsiderOrGatewayFailure()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(BaseTime);
        var repo = new FakeSubOrderRepository();
        var vendors = new FakeVendorsStoreGateway();
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid memberId = Guid.CreateVersion7();
        Guid outsiderId = Guid.CreateVersion7();
        Guid adminId = Guid.CreateVersion7();
        vendors.AddMember(storeId, memberId);

        SubOrder order1 = CreatePlacedSubOrder(buyerId, storeId, clock);
        SubOrder order2 = CreatePlacedSubOrder(buyerId, storeId, clock);
        Assert.True(order1.Confirm(clock).IsSuccess);
        Assert.True(order2.Confirm(clock).IsSuccess);
        repo.Items.AddRange([order1, order2]);

        var handler = new CancelOrderCommandHandler(
            repo,
            vendors,
            clock,
            NullLogger<CancelOrderCommandHandler>.Instance);

        Result<CancelOrderResponse> denied = await handler.HandleAsync(
            new CancelOrderCommand(order1.Id.Value, outsiderId, IsAdmin: false, "Not mine"),
            ct);
        Assert.True(denied.IsFailure);
        Assert.Equal(ErrorType.Forbidden, denied.Error.Type);
        Assert.Equal(SubOrderStatus.Confirmed, order1.Status);

        vendors.Failure = OrderUseCaseErrors.VendorsGatewayUnavailable;
        Result<CancelOrderResponse> failedClosed = await handler.HandleAsync(
            new CancelOrderCommand(order1.Id.Value, memberId, IsAdmin: false, "Out of stock"),
            ct);
        Assert.True(failedClosed.IsFailure);
        Assert.Equal(OrderUseCaseErrors.VendorsGatewayUnavailable.Code, failedClosed.Error.Code);
        vendors.Failure = null;

        Result<CancelOrderResponse> vendorCancelled = await handler.HandleAsync(
            new CancelOrderCommand(order1.Id.Value, memberId, IsAdmin: false, "Vendor stock-out"),
            ct);
        Assert.True(vendorCancelled.IsSuccess);
        Assert.Equal(SubOrderStatus.Cancelled, order1.Status);

        Result<CancelOrderResponse> adminCancelled = await handler.HandleAsync(
            new CancelOrderCommand(order2.Id.Value, adminId, IsAdmin: true, "Admin override"),
            ct);
        Assert.True(adminCancelled.IsSuccess);
        Assert.Equal(SubOrderStatus.Cancelled, order2.Status);
    }

    [Fact]
    public async Task CancelOrder_WhenShippedOrAlreadyCancelledOrMissing_ReturnsConflictOrNotFound()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(BaseTime);
        var repo = new FakeSubOrderRepository();
        var vendors = new FakeVendorsStoreGateway();
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();

        SubOrder shipped = CreatePlacedSubOrder(buyerId, storeId, clock);
        Assert.True(shipped.Confirm(clock).IsSuccess);
        Assert.True(shipped.Pack(clock).IsSuccess);
        Assert.True(shipped.MarkShipped(Guid.CreateVersion7(), clock).IsSuccess);

        SubOrder alreadyCancelled = CreatePlacedSubOrder(buyerId, storeId, clock);
        Assert.True(alreadyCancelled.Cancel("First cancel", clock).IsSuccess);
        repo.Items.AddRange([shipped, alreadyCancelled]);

        var handler = new CancelOrderCommandHandler(
            repo,
            vendors,
            clock,
            NullLogger<CancelOrderCommandHandler>.Instance);

        Result<CancelOrderResponse> missing = await handler.HandleAsync(
            new CancelOrderCommand(Guid.CreateVersion7(), buyerId, IsAdmin: false, "No order"),
            ct);
        Assert.True(missing.IsFailure);
        Assert.Equal(ErrorType.NotFound, missing.Error.Type);

        Result<CancelOrderResponse> postShip = await handler.HandleAsync(
            new CancelOrderCommand(shipped.Id.Value, buyerId, IsAdmin: false, "Too late"),
            ct);
        Assert.True(postShip.IsFailure);
        Assert.Equal(ErrorType.Conflict, postShip.Error.Type);
        Assert.Equal(OrderUseCaseErrors.CannotCancelAfterShipmentErrorCode, postShip.Error.Code);

        Result<CancelOrderResponse> duplicate = await handler.HandleAsync(
            new CancelOrderCommand(alreadyCancelled.Id.Value, buyerId, IsAdmin: false, "Again"),
            ct);
        Assert.True(duplicate.IsFailure);
        Assert.Equal(ErrorType.Conflict, duplicate.Error.Type);
        Assert.Equal(SubOrderErrors.AlreadyCancelled.Code, duplicate.Error.Code);

        var validator = new CancelOrderCommandValidator();
        Assert.False(validator.Validate(new CancelOrderCommand(shipped.Id.Value, buyerId, IsAdmin: false, "   ")).IsValid);
    }

    [Fact]
    public async Task CancelOrderLine_WhenConfirmedThreeLineOrder_CancelsSingleLineRecalculatesTotalsAndLeavesOtherTwoActive()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(BaseTime);
        var repo = new FakeSubOrderRepository();
        var readRepo = new FakeOrderReadRepository(repo);
        var vendors = new FakeVendorsStoreGateway();
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid vendorMemberId = Guid.CreateVersion7();
        vendors.AddMember(storeId, vendorMemberId);

        SubOrder subOrder = CreatePlacedSubOrder(buyerId, storeId, clock, "SKU-1", "SKU-2", "SKU-3");
        Assert.True(subOrder.Confirm(clock).IsSuccess);
        subOrder.ClearDomainEvents();
        repo.Items.Add(subOrder);
        clock.Advance(TimeSpan.FromMinutes(8));

        OrderLine targetLine = subOrder.Lines[1];
        var handler = new CancelOrderLineCommandHandler(
            repo,
            vendors,
            clock,
            NullLogger<CancelOrderLineCommandHandler>.Instance);

        Result<CancelOrderLineResponse> result = await handler.HandleAsync(
            new CancelOrderLineCommand(subOrder.Id.Value, targetLine.Id.Value, vendorMemberId, IsAdmin: false, "Stock-out"),
            ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(SubOrderStatus.Confirmed, subOrder.Status);
        Assert.True(targetLine.IsCancelled);
        Assert.False(subOrder.Lines[0].IsCancelled);
        Assert.False(subOrder.Lines[2].IsCancelled);
        Assert.Equal(20_000, subOrder.Subtotal.MinorUnits);
        Assert.Equal(25_000, subOrder.Total.MinorUnits);
        Assert.Equal(10_000, result.Value.CancelledLineMinorUnits);
        Assert.Equal(20_000, result.Value.RemainingSubtotalMinorUnits);
        Assert.Equal(25_000, result.Value.RemainingTotalMinorUnits);
        Assert.Equal("Confirmed", result.Value.SubOrderStatus);
        Assert.Equal("Stock-out", result.Value.Reason);
        Assert.Equal(clock.GetUtcNow(), result.Value.CancelledAt);

        LineCancelledDomainEvent lineEvt = Assert.Single(subOrder.DomainEvents.OfType<LineCancelledDomainEvent>());
        Assert.Equal(targetLine.Id, lineEvt.OrderLineId);
        Assert.Equal(targetLine.SkuId, lineEvt.SkuId);
        Assert.Equal(10_000, lineEvt.LineNetAmount.MinorUnits);
        Assert.DoesNotContain(subOrder.DomainEvents, e => e is OrderCancelledDomainEvent);

        IReadOnlyList<VendorPickListLine> pickLines = await readRepo.ListVendorPickListAsync(storeId, 50, ct);
        Assert.Equal(["SKU-1", "SKU-3"], pickLines.Select(l => l.SkuCode).OrderBy(static s => s, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public async Task CancelOrderLine_WhenLastLineCancelled_AutoCancelsSubOrderAndAllowsAdminWhileDenyingBuyerAndOutsider()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(BaseTime);
        var repo = new FakeSubOrderRepository();
        var vendors = new FakeVendorsStoreGateway();
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid outsiderId = Guid.CreateVersion7();
        Guid adminId = Guid.CreateVersion7();

        SubOrder singleLine = CreatePlacedSubOrder(buyerId, storeId, clock, "SKU-ONLY");
        Assert.True(singleLine.Confirm(clock).IsSuccess);
        singleLine.ClearDomainEvents();
        repo.Items.Add(singleLine);

        var handler = new CancelOrderLineCommandHandler(
            repo,
            vendors,
            clock,
            NullLogger<CancelOrderLineCommandHandler>.Instance);

        // Buyer cannot cancel individual lines (vendor stock-out flow)
        Result<CancelOrderLineResponse> buyerDenied = await handler.HandleAsync(
            new CancelOrderLineCommand(singleLine.Id.Value, singleLine.Lines[0].Id.Value, buyerId, IsAdmin: false, "Buyer try"),
            ct);
        Assert.True(buyerDenied.IsFailure);
        Assert.Equal(ErrorType.Forbidden, buyerDenied.Error.Type);

        // Unrelated user denied
        Result<CancelOrderLineResponse> outsiderDenied = await handler.HandleAsync(
            new CancelOrderLineCommand(singleLine.Id.Value, singleLine.Lines[0].Id.Value, outsiderId, IsAdmin: false, "Outsider"),
            ct);
        Assert.True(outsiderDenied.IsFailure);
        Assert.Equal(ErrorType.Forbidden, outsiderDenied.Error.Type);

        // Admin cancels the last remaining line -> auto-cancels SubOrder with shipping fee refundable
        Result<CancelOrderLineResponse> adminOk = await handler.HandleAsync(
            new CancelOrderLineCommand(singleLine.Id.Value, singleLine.Lines[0].Id.Value, adminId, IsAdmin: true, "Stock-out"),
            ct);
        Assert.True(adminOk.IsSuccess);
        Assert.Equal("Cancelled", adminOk.Value.SubOrderStatus);
        Assert.Equal(0, adminOk.Value.RemainingTotalMinorUnits);
        Assert.Single(singleLine.DomainEvents.OfType<LineCancelledDomainEvent>());
        OrderCancelledDomainEvent orderCancelled = Assert.Single(singleLine.DomainEvents.OfType<OrderCancelledDomainEvent>());
        Assert.Equal(5_000, orderCancelled.RefundableAmount.MinorUnits);
    }

    [Fact]
    public async Task CancelOrderLine_WhenShippedOrMissingOrDuplicateOrInvalid_ReturnsExpectedErrors()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(BaseTime);
        var repo = new FakeSubOrderRepository();
        var vendors = new FakeVendorsStoreGateway();
        Guid storeId = Guid.CreateVersion7();
        Guid memberId = Guid.CreateVersion7();
        vendors.AddMember(storeId, memberId);

        SubOrder shipped = CreatePlacedSubOrder(Guid.CreateVersion7(), storeId, clock, "SKU-S1", "SKU-S2");
        Assert.True(shipped.Confirm(clock).IsSuccess);
        Assert.True(shipped.Pack(clock).IsSuccess);
        Assert.True(shipped.MarkShipped(Guid.CreateVersion7(), clock).IsSuccess);

        SubOrder confirmed = CreatePlacedSubOrder(Guid.CreateVersion7(), storeId, clock, "SKU-C1", "SKU-C2");
        Assert.True(confirmed.Confirm(clock).IsSuccess);
        Assert.True(confirmed.CancelLine(confirmed.Lines[0].Id, "First cancel", clock).IsSuccess);
        repo.Items.AddRange([shipped, confirmed]);

        var handler = new CancelOrderLineCommandHandler(
            repo,
            vendors,
            clock,
            NullLogger<CancelOrderLineCommandHandler>.Instance);

        Result<CancelOrderLineResponse> missingOrder = await handler.HandleAsync(
            new CancelOrderLineCommand(Guid.CreateVersion7(), Guid.CreateVersion7(), memberId, IsAdmin: false, "Missing"),
            ct);
        Assert.Equal(ErrorType.NotFound, missingOrder.Error.Type);

        Result<CancelOrderLineResponse> missingLine = await handler.HandleAsync(
            new CancelOrderLineCommand(confirmed.Id.Value, Guid.CreateVersion7(), memberId, IsAdmin: false, "Missing line"),
            ct);
        Assert.Equal(SubOrderErrors.LineNotFound.Code, missingLine.Error.Code);

        Result<CancelOrderLineResponse> duplicateLine = await handler.HandleAsync(
            new CancelOrderLineCommand(confirmed.Id.Value, confirmed.Lines[0].Id.Value, memberId, IsAdmin: false, "Again"),
            ct);
        Assert.Equal(SubOrderErrors.LineAlreadyCancelled.Code, duplicateLine.Error.Code);

        Result<CancelOrderLineResponse> postShip = await handler.HandleAsync(
            new CancelOrderLineCommand(shipped.Id.Value, shipped.Lines[0].Id.Value, memberId, IsAdmin: false, "Too late"),
            ct);
        Assert.Equal(OrderUseCaseErrors.CannotCancelAfterShipmentErrorCode, postShip.Error.Code);

        var validator = new CancelOrderLineCommandValidator();
        Assert.False(validator.Validate(new CancelOrderLineCommand(confirmed.Id.Value, Guid.Empty, memberId, false, "Out of stock")).IsValid);
        Assert.False(validator.Validate(new CancelOrderLineCommand(confirmed.Id.Value, confirmed.Lines[1].Id.Value, memberId, false, "   ")).IsValid);
    }

    internal static SubOrder CreatePlacedSubOrder(
        Guid buyerId,
        Guid storeId,
        TimeProvider clock,
        params string[] skuCodes)
    {
        if (skuCodes.Length == 0)
        {
            skuCodes = ["SKU-1"];
        }

        Address address = Address.Create(
            "Salma Hassan",
            "+201001234567",
            "12 Maadi St",
            null,
            "Cairo",
            "EG-C",
            "11728",
            "EG").Value;
        Money shippingFee = Money.FromMinorUnits(5_000, Currency.Egp).Value;

        List<OrderLineInput> lines = [];
        foreach (string code in skuCodes)
        {
            Quantity qty = Quantity.CreatePositive(1).Value;
            Money unit = Money.FromMinorUnits(10_000, Currency.Egp).Value;
            Money tax = Money.FromMinorUnits(1_228, Currency.Egp).Value;
            PriceSnapshot snap = PriceSnapshot.Create(
                unit,
                qty,
                Money.Zero(Currency.Egp),
                0.14m,
                tax,
                0.10m,
                clock.GetUtcNow()).Value;
            lines.Add(new OrderLineInput(storeId, Guid.CreateVersion7(), code, qty, snap));
        }

        return SubOrder.Place(
            OrderGroupId.New(clock),
            buyerId,
            storeId,
            address,
            shippingFee,
            lines,
            clock).Value;
    }
}
