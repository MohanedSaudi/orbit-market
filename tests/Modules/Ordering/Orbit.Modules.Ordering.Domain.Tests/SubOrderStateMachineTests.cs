using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Ordering.Domain.Orders.Events;

namespace Orbit.Modules.Ordering.Domain.Tests;

public sealed class SubOrderStateMachineTests
{
    private readonly FakeTimeProvider _clock = new();

    [Fact]
    public void HappyPath_PlacedToCompleted_TransitionsAndRaisesEvents()
    {
        SubOrder subOrder = CreatePlacedSubOrder(shippingMinorUnits: 5_000, lineUnitPrices: [10_000, 20_000]);

        Assert.Equal(SubOrderStatus.Placed, subOrder.Status);
        Assert.Equal(30_000, subOrder.Subtotal.MinorUnits);
        Assert.Equal(35_000, subOrder.Total.MinorUnits);
        Assert.Contains(subOrder.DomainEvents, e => e is OrderPlacedDomainEvent);

        Assert.True(subOrder.Confirm(_clock).IsSuccess);
        Assert.Equal(SubOrderStatus.Confirmed, subOrder.Status);
        Assert.NotNull(subOrder.ConfirmedAt);
        Assert.Contains(subOrder.DomainEvents, e => e is OrderConfirmedDomainEvent);

        Assert.True(subOrder.Pack(_clock).IsSuccess);
        Assert.Equal(SubOrderStatus.Packed, subOrder.Status);
        Assert.NotNull(subOrder.PackedAt);
        Assert.Contains(subOrder.DomainEvents, e => e is OrderPackedDomainEvent);

        Guid shipmentId = Guid.CreateVersion7();
        Assert.True(subOrder.MarkShipped(shipmentId, _clock).IsSuccess);
        Assert.Equal(SubOrderStatus.Shipped, subOrder.Status);
        Assert.Equal(shipmentId, subOrder.ShipmentId);
        Assert.Contains(subOrder.DomainEvents, e => e is OrderShippedDomainEvent);

        Assert.True(subOrder.MarkDelivered(_clock).IsSuccess);
        Assert.Equal(SubOrderStatus.Delivered, subOrder.Status);
        Assert.Equal(_clock.GetUtcNow().AddDays(SubOrder.DefaultReturnWindowDays), subOrder.ReturnWindowClosesAt);
        Assert.Contains(subOrder.DomainEvents, e => e is OrderDeliveredDomainEvent);

        // Closing before 14 days must fail
        Result earlyClose = subOrder.CloseReturnWindow(_clock);
        Assert.True(earlyClose.IsFailure);
        Assert.Equal(SubOrderErrors.ReturnWindowStillOpen.Code, earlyClose.Error.Code);

        // Advance past 14-day return window
        _clock.Advance(TimeSpan.FromDays(14));
        Assert.True(subOrder.CloseReturnWindow(_clock).IsSuccess);
        Assert.Equal(SubOrderStatus.Completed, subOrder.Status);
        Assert.NotNull(subOrder.CompletedAt);
        Assert.Contains(subOrder.DomainEvents, e => e is ReturnWindowClosedDomainEvent);
        Assert.Contains(subOrder.DomainEvents, e => e is OrderCompletedDomainEvent);
    }

    [Theory]
    [InlineData(nameof(SubOrderStatus.Placed))]
    [InlineData(nameof(SubOrderStatus.Confirmed))]
    [InlineData(nameof(SubOrderStatus.Packed))]
    public void Cancel_BeforeShipment_SucceedsAndRaisesOrderCancelled(string targetStateName)
    {
        SubOrderStatus targetState = Enum.Parse<SubOrderStatus>(targetStateName);
        SubOrder subOrder = CreateSubOrderInState(targetState);
        subOrder.ClearDomainEvents();

        Result cancel = subOrder.Cancel("Buyer changed mind", _clock);

        Assert.True(cancel.IsSuccess);
        Assert.Equal(SubOrderStatus.Cancelled, subOrder.Status);
        Assert.Equal("Buyer changed mind", subOrder.CancellationReason);
        Assert.NotNull(subOrder.CancelledAt);
        Assert.Single(subOrder.DomainEvents, e => e is OrderCancelledDomainEvent);
    }

    [Theory]
    [InlineData(nameof(SubOrderStatus.Shipped))]
    [InlineData(nameof(SubOrderStatus.Delivered))]
    [InlineData(nameof(SubOrderStatus.ReturnRequested))]
    [InlineData(nameof(SubOrderStatus.Returned))]
    [InlineData(nameof(SubOrderStatus.ReturnedToSender))]
    [InlineData(nameof(SubOrderStatus.Refunded))]
    [InlineData(nameof(SubOrderStatus.Completed))]
    public void Cancel_AfterShipment_ReturnsCannotCancelAfterShipmentConflict(string targetStateName)
    {
        SubOrderStatus targetState = Enum.Parse<SubOrderStatus>(targetStateName);
        SubOrder subOrder = CreateSubOrderInState(targetState);
        subOrder.ClearDomainEvents();

        Result cancel = subOrder.Cancel("Too late", _clock);

        Assert.True(cancel.IsFailure);
        Assert.Equal(SubOrderErrors.CannotCancelAfterShipment, cancel.Error);
        Assert.Equal(ErrorType.Conflict, cancel.Error.Type);
        Assert.Equal(targetState, subOrder.Status);
        Assert.Empty(subOrder.DomainEvents);
    }

    [Fact]
    public void Cancel_WhenAlreadyCancelled_ReturnsAlreadyCancelled()
    {
        SubOrder subOrder = CreatePlacedSubOrder();
        Assert.True(subOrder.Cancel("Duplicate", _clock).IsSuccess);

        Result second = subOrder.Cancel("Duplicate again", _clock);

        Assert.True(second.IsFailure);
        Assert.Equal(SubOrderErrors.AlreadyCancelled, second.Error);
        Assert.Equal(ErrorType.Conflict, second.Error.Type);
    }

    [Fact]
    public void Cancel_WithBlankReason_ReturnsValidationError()
    {
        SubOrder subOrder = CreatePlacedSubOrder();

        Result result = subOrder.Cancel("   ", _clock);

        Assert.True(result.IsFailure);
        Assert.Equal(SubOrderErrors.CancellationReasonRequired, result.Error);
    }

    [Fact]
    public void IllegalTransitions_ReturnConflictErrors()
    {
        SubOrder subOrder = CreatePlacedSubOrder();

        Assert.Equal(ErrorType.Conflict, subOrder.Pack(_clock).Error.Type);
        Assert.Equal(ErrorType.Conflict, subOrder.MarkShipped(Guid.CreateVersion7(), _clock).Error.Type);
        Assert.Equal(ErrorType.Conflict, subOrder.MarkDelivered(_clock).Error.Type);
        Assert.Equal(ErrorType.Conflict, subOrder.RequestReturn(_clock).Error.Type);
        Assert.Equal(ErrorType.Conflict, subOrder.RejectReturn(_clock).Error.Type);
        Assert.Equal(ErrorType.Conflict, subOrder.MarkReturned(_clock).Error.Type);
        Assert.Equal(ErrorType.Conflict, subOrder.MarkReturnedToSender(_clock).Error.Type);
        Assert.Equal(ErrorType.Conflict, subOrder.MarkRefunded(_clock).Error.Type);
        Assert.Equal(ErrorType.Conflict, subOrder.CloseReturnWindow(_clock).Error.Type);

        Assert.True(subOrder.Confirm(_clock).IsSuccess);
        Assert.Equal(ErrorType.Conflict, subOrder.Confirm(_clock).Error.Type);

        Assert.True(subOrder.Pack(_clock).IsSuccess);
        Result emptyShipment = subOrder.MarkShipped(Guid.Empty, _clock);
        Assert.Equal(SubOrderErrors.InvalidShipmentId, emptyShipment.Error);
    }

    [Fact]
    public void ReturnFlow_RequestRejectReRequestAndComplete_FollowsStateMachine()
    {
        SubOrder subOrder = CreateSubOrderInState(SubOrderStatus.Delivered);

        Assert.True(subOrder.RequestReturn(_clock).IsSuccess);
        Assert.Equal(SubOrderStatus.ReturnRequested, subOrder.Status);

        Assert.True(subOrder.RejectReturn(_clock).IsSuccess);
        Assert.Equal(SubOrderStatus.Delivered, subOrder.Status);

        Assert.True(subOrder.RequestReturn(_clock).IsSuccess);
        Assert.True(subOrder.MarkReturned(_clock).IsSuccess);
        Assert.Equal(SubOrderStatus.Returned, subOrder.Status);
    }

    [Fact]
    public void RequestReturn_AfterReturnWindowCloses_ReturnsConflictError()
    {
        SubOrder subOrder = CreateSubOrderInState(SubOrderStatus.Delivered);
        _clock.Advance(TimeSpan.FromDays(15));

        Result result = subOrder.RequestReturn(_clock);

        Assert.True(result.IsFailure);
        Assert.Equal(SubOrderErrors.ReturnWindowClosed, result.Error);
    }

    [Fact]
    public void ReturnedToSender_TransitionsToRefunded()
    {
        SubOrder subOrder = CreateSubOrderInState(SubOrderStatus.Shipped);

        Assert.True(subOrder.MarkReturnedToSender(_clock).IsSuccess);
        Assert.Equal(SubOrderStatus.ReturnedToSender, subOrder.Status);

        Assert.True(subOrder.MarkRefunded(_clock).IsSuccess);
        Assert.Equal(SubOrderStatus.Refunded, subOrder.Status);
    }

    [Fact]
    public void CancelLine_BeforeShipment_RecalculatesTotalsAndAutoCancelsWhenLastLineCancelled()
    {
        SubOrder subOrder = CreatePlacedSubOrder(shippingMinorUnits: 3_000, lineUnitPrices: [10_000, 15_000]);
        subOrder.ClearDomainEvents();
        OrderLine first = subOrder.Lines[0];
        OrderLine second = subOrder.Lines[1];

        Result cancelFirst = subOrder.CancelLine(first.Id, "Out of stock", _clock);

        Assert.True(cancelFirst.IsSuccess);
        Assert.True(first.IsCancelled);
        Assert.Equal(15_000, subOrder.Subtotal.MinorUnits);
        Assert.Equal(18_000, subOrder.Total.MinorUnits);
        Assert.Equal(SubOrderStatus.Placed, subOrder.Status);
        Assert.Single(subOrder.DomainEvents, e => e is LineCancelledDomainEvent);

        // Cancelling same line again fails
        Result duplicateLine = subOrder.CancelLine(first.Id, "Again", _clock);
        Assert.Equal(SubOrderErrors.LineAlreadyCancelled, duplicateLine.Error);

        // Unknown line fails
        Result unknownLine = subOrder.CancelLine(OrderLineId.New(_clock), "Missing", _clock);
        Assert.Equal(SubOrderErrors.LineNotFound, unknownLine.Error);

        // Cancelling last remaining line auto-cancels the SubOrder
        Result cancelSecond = subOrder.CancelLine(second.Id, "Out of stock too", _clock);
        Assert.True(cancelSecond.IsSuccess);
        Assert.Equal(0, subOrder.Subtotal.MinorUnits);
        Assert.Equal(0, subOrder.Total.MinorUnits);
        Assert.Equal(SubOrderStatus.Cancelled, subOrder.Status);
        Assert.Contains(subOrder.DomainEvents, e => e is OrderCancelledDomainEvent);
    }

    [Fact]
    public void CancelLine_AfterShipment_ReturnsCannotCancelAfterShipment()
    {
        SubOrder subOrder = CreateSubOrderInState(SubOrderStatus.Shipped);

        Result result = subOrder.CancelLine(subOrder.Lines[0].Id, "Too late", _clock);

        Assert.True(result.IsFailure);
        Assert.Equal(SubOrderErrors.CannotCancelAfterShipment, result.Error);
    }

    [Fact]
    public void Place_EnforcesSingleVendorCurrencyAndLineInvariants()
    {
        OrderGroupId groupId = OrderGroupId.New(_clock);
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Address address = CreateValidAddress();
        Money shipping = Money.FromMinorUnits(2_000, Currency.Egp).Value;

        // Empty lines rejected
        Assert.Equal(
            SubOrderErrors.EmptyLines,
            SubOrder.Place(groupId, buyerId, storeId, address, shipping, [], _clock).Error);

        // Invalid buyer / store / returnWindow rejected
        OrderLineInput validLine = CreateLineInput(storeId, 10_000);
        Assert.Equal(
            SubOrderErrors.InvalidBuyerId,
            SubOrder.Place(groupId, Guid.Empty, storeId, address, shipping, [validLine], _clock).Error);
        Assert.Equal(
            SubOrderErrors.InvalidStoreId,
            SubOrder.Place(groupId, buyerId, Guid.Empty, address, shipping, [validLine], _clock).Error);
        Assert.Equal(
            SubOrderErrors.InvalidReturnWindow,
            SubOrder.Place(groupId, buyerId, storeId, address, shipping, [validLine], _clock, returnWindowDays: 0).Error);

        // Cross-vendor line rejected
        OrderLineInput otherVendorLine = CreateLineInput(Guid.CreateVersion7(), 5_000);
        Assert.Equal(
            SubOrderErrors.VendorMismatch,
            SubOrder.Place(groupId, buyerId, storeId, address, shipping, [validLine, otherVendorLine], _clock).Error);

        // Mismatched shipping currency rejected
        Money sarShipping = Money.FromMinorUnits(2_000, Currency.Sar).Value;
        Assert.Equal(
            SubOrderErrors.CurrencyMismatch,
            SubOrder.Place(groupId, buyerId, storeId, address, sarShipping, [validLine], _clock).Error);
    }

    [Fact]
    public void PriceSnapshot_ValidatesEgypt14PercentVatAndImmutability()
    {
        Money unitPrice = Money.FromMinorUnits(11_400, Currency.Egp).Value; // 114.00 EGP VAT-inclusive
        Quantity qty = Quantity.CreatePositive(2).Value;
        Money discount = Money.FromMinorUnits(2_800, Currency.Egp).Value;    // Net = 200.00 EGP
        Money vat = Money.FromMinorUnits(2_456, Currency.Egp).Value;         // 200 * 14 / 114 = 24.56 EGP

        Result<PriceSnapshot> created = PriceSnapshot.Create(
            unitPrice,
            qty,
            discount,
            taxRate: 0.14m,
            taxAmount: vat,
            commissionRate: 0.10m,
            pricedAt: _clock.GetUtcNow());

        Assert.True(created.IsSuccess);
        PriceSnapshot snap = created.Value;
        Assert.Equal(22_800, snap.GrossAmount.MinorUnits);
        Assert.Equal(2_800, snap.DiscountAmount.MinorUnits);
        Assert.Equal(20_000, snap.NetAmount.MinorUnits);
        Assert.Equal(0.14m, snap.TaxRate);
        Assert.Equal(2_456, snap.TaxAmount.MinorUnits);
        Assert.Equal(0.10m, snap.CommissionRate);

        // VAT-exempt (0%) with non-zero tax rejected
        Assert.True(PriceSnapshot.Create(
            unitPrice, qty, Money.Zero(Currency.Egp), 0m, vat, 0.10m, _clock.GetUtcNow()).IsFailure);

        // VAT-exempt (0%) with zero tax succeeds
        Assert.True(PriceSnapshot.Create(
            unitPrice, qty, Money.Zero(Currency.Egp), 0m, Money.Zero(Currency.Egp), 0.10m, _clock.GetUtcNow()).IsSuccess);

        // Discount > Gross rejected
        Money hugeDiscount = Money.FromMinorUnits(50_000, Currency.Egp).Value;
        Assert.True(PriceSnapshot.Create(
            unitPrice, qty, hugeDiscount, 0.14m, Money.Zero(Currency.Egp), 0.10m, _clock.GetUtcNow()).IsFailure);

        // Invalid taxRate (>= 1 or < 0) and commissionRate (> 1 or < 0) rejected
        Assert.True(PriceSnapshot.Create(unitPrice, qty, Money.Zero(Currency.Egp), 1.0m, vat, 0.10m, _clock.GetUtcNow()).IsFailure);
        Assert.True(PriceSnapshot.Create(unitPrice, qty, Money.Zero(Currency.Egp), -0.01m, vat, 0.10m, _clock.GetUtcNow()).IsFailure);
        Assert.True(PriceSnapshot.Create(unitPrice, qty, Money.Zero(Currency.Egp), 0.14m, vat, 1.5m, _clock.GetUtcNow()).IsFailure);

        // Currency mismatch rejected
        Money sarDiscount = Money.FromMinorUnits(100, Currency.Sar).Value;
        Assert.True(PriceSnapshot.Create(unitPrice, qty, sarDiscount, 0.14m, vat, 0.10m, _clock.GetUtcNow()).IsFailure);

        // CreateFromAmounts enforces gross - discount == net
        Assert.True(PriceSnapshot.CreateFromAmounts(
            unitPrice,
            Money.FromMinorUnits(22_800, Currency.Egp).Value,
            discount,
            Money.FromMinorUnits(19_999, Currency.Egp).Value,
            0.14m,
            vat,
            0.10m,
            _clock.GetUtcNow()).IsFailure);
    }

    [Fact]
    public void Address_ValidatesFieldsNormalizesCodesAndSupportsAnonymization()
    {
        Result<Address> valid = Address.Create(
            "  Ahmed Hassan ",
            "+201001234567",
            "15 Tahrir St",
            "Apt 4",
            "Cairo",
            " eg-c ",
            "11511",
            "eg");

        Assert.True(valid.IsSuccess);
        Assert.Equal("Ahmed Hassan", valid.Value.RecipientName);
        Assert.Equal("EG-C", valid.Value.GovernorateCode);
        Assert.Equal("EG", valid.Value.CountryCode);

        // Missing required fields rejected
        Assert.True(Address.Create("", "+201001234567", "Line1", null, "Cairo", "EG-C").IsFailure);
        Assert.True(Address.Create("Ahmed", "", "Line1", null, "Cairo", "EG-C").IsFailure);
        Assert.True(Address.Create("Ahmed", "+201001234567", "", null, "Cairo", "EG-C").IsFailure);
        Assert.True(Address.Create("Ahmed", "+201001234567", "Line1", null, "", "EG-C").IsFailure);
        Assert.True(Address.Create("Ahmed", "+201001234567", "Line1", null, "Cairo", "").IsFailure);
        Assert.True(Address.Create("Ahmed", "+201001234567", "Line1", null, "Cairo", "EG-C", null, "EGY").IsFailure);

        Address anonymized = Address.Anonymized("eg");
        Assert.Equal("ANONYMIZED", anonymized.RecipientName);
        Assert.Equal("EG", anonymized.CountryCode);
        Assert.Equal("EG", Address.Anonymized("INVALID").CountryCode);

        // Oversized optional fields rejected
        string tooLong = new('a', 201);
        Assert.True(Address.Create("Ahmed", "+201001234567", "Line1", tooLong, "Cairo", "EG-C").IsFailure);
        Assert.True(Address.Create("Ahmed", "+201001234567", "Line1", null, "Cairo", "EG-C", new string('1', 21)).IsFailure);
    }

    [Fact]
    public void DomainEventsOrderLineAndValueObjectEdgeCases_AreCovered()
    {
        SubOrder subOrder = CreatePlacedSubOrder(shippingMinorUnits: 1_000, lineUnitPrices: [10_000, 15_000]);
        Assert.Equal(subOrder.Id, SubOrderId.From(subOrder.Id.Value));
        Assert.Equal(subOrder.Lines[0].Id, OrderLineId.From(subOrder.Lines[0].Id.Value));
        PriceSnapshotId snapId = PriceSnapshotId.New(_clock);
        Assert.Equal(snapId, PriceSnapshotId.From(snapId.Value));

        OrderPlacedDomainEvent placed = Assert.IsType<OrderPlacedDomainEvent>(Assert.Single(subOrder.DomainEvents));
        Assert.Equal(subOrder.Id, placed.SubOrderId);
        Assert.Equal(subOrder.OrderGroupId, placed.OrderGroupId);
        Assert.Equal(subOrder.BuyerId, placed.BuyerId);
        Assert.Equal(subOrder.StoreId, placed.StoreId);
        Assert.Equal(subOrder.Total, placed.Total);

        OrderLine line = subOrder.Lines[0];
        Assert.Equal(subOrder.Id, line.SubOrderId);
        Assert.Equal(line.LineTotal, line.ActiveTotal);
        Assert.Equal("SKU-001", line.SkuCode);
        Assert.NotEqual(Guid.Empty, line.SkuId);

        // CancelLine validation and event payload
        Assert.Equal(SubOrderErrors.CancellationReasonRequired, subOrder.CancelLine(line.Id, " ", _clock).Error);
        subOrder.ClearDomainEvents();
        Assert.True(subOrder.CancelLine(line.Id, "Shortage", _clock).IsSuccess);
        Assert.True(line.ActiveTotal.IsZero);
        Assert.NotNull(line.CancelledAt);
        Assert.Equal("Shortage", line.CancellationReason);
        LineCancelledDomainEvent lineEvt = Assert.IsType<LineCancelledDomainEvent>(Assert.Single(subOrder.DomainEvents));
        Assert.Equal(subOrder.Id, lineEvt.SubOrderId);
        Assert.Equal(subOrder.OrderGroupId, lineEvt.OrderGroupId);
        Assert.Equal(line.Id, lineEvt.OrderLineId);
        Assert.Equal(subOrder.StoreId, lineEvt.StoreId);
        Assert.Equal(line.SkuId, lineEvt.SkuId);
        Assert.Equal(line.Quantity.Value, lineEvt.Quantity);
        Assert.Equal(line.LineTotal, lineEvt.LineNetAmount);
        Assert.Equal("Shortage", lineEvt.Reason);

        // Walk remaining transitions and inspect every domain event
        subOrder.ClearDomainEvents();
        Assert.True(subOrder.Confirm(_clock).IsSuccess);
        OrderConfirmedDomainEvent confirmed = Assert.IsType<OrderConfirmedDomainEvent>(Assert.Single(subOrder.DomainEvents));
        Assert.Equal(subOrder.Id, confirmed.SubOrderId);
        Assert.Equal(subOrder.OrderGroupId, confirmed.OrderGroupId);
        Assert.Equal(subOrder.BuyerId, confirmed.BuyerId);
        Assert.Equal(subOrder.StoreId, confirmed.StoreId);

        subOrder.ClearDomainEvents();
        Assert.True(subOrder.Pack(_clock).IsSuccess);
        OrderPackedDomainEvent packed = Assert.IsType<OrderPackedDomainEvent>(Assert.Single(subOrder.DomainEvents));
        Assert.Equal(subOrder.Id, packed.SubOrderId);
        Assert.Equal(subOrder.OrderGroupId, packed.OrderGroupId);
        Assert.Equal(subOrder.BuyerId, packed.BuyerId);
        Assert.Equal(subOrder.StoreId, packed.StoreId);

        subOrder.ClearDomainEvents();
        Guid shipmentId = Guid.CreateVersion7();
        Assert.True(subOrder.MarkShipped(shipmentId, _clock).IsSuccess);
        OrderShippedDomainEvent shipped = Assert.IsType<OrderShippedDomainEvent>(Assert.Single(subOrder.DomainEvents));
        Assert.Equal(subOrder.Id, shipped.SubOrderId);
        Assert.Equal(subOrder.OrderGroupId, shipped.OrderGroupId);
        Assert.Equal(subOrder.BuyerId, shipped.BuyerId);
        Assert.Equal(subOrder.StoreId, shipped.StoreId);
        Assert.Equal(shipmentId, shipped.ShipmentId);

        subOrder.ClearDomainEvents();
        Assert.True(subOrder.MarkDelivered(_clock).IsSuccess);
        OrderDeliveredDomainEvent delivered = Assert.IsType<OrderDeliveredDomainEvent>(Assert.Single(subOrder.DomainEvents));
        Assert.Equal(subOrder.Id, delivered.SubOrderId);
        Assert.Equal(subOrder.OrderGroupId, delivered.OrderGroupId);
        Assert.Equal(subOrder.BuyerId, delivered.BuyerId);
        Assert.Equal(subOrder.StoreId, delivered.StoreId);
        Assert.Equal(subOrder.ReturnWindowClosesAt, delivered.ReturnWindowClosesAt);

        subOrder.ClearDomainEvents();
        _clock.Advance(TimeSpan.FromDays(14));
        Assert.True(subOrder.CloseReturnWindow(_clock).IsSuccess);
        ReturnWindowClosedDomainEvent closed = Assert.Single(subOrder.DomainEvents.OfType<ReturnWindowClosedDomainEvent>());
        Assert.Equal(subOrder.Id, closed.SubOrderId);
        Assert.Equal(subOrder.OrderGroupId, closed.OrderGroupId);
        Assert.Equal(subOrder.StoreId, closed.StoreId);
        Assert.Equal(subOrder.Total, closed.Total);

        OrderCompletedDomainEvent completed = Assert.Single(subOrder.DomainEvents.OfType<OrderCompletedDomainEvent>());
        Assert.Equal(subOrder.Id, completed.SubOrderId);
        Assert.Equal(subOrder.OrderGroupId, completed.OrderGroupId);
        Assert.Equal(subOrder.BuyerId, completed.BuyerId);
        Assert.Equal(subOrder.StoreId, completed.StoreId);
        Assert.Equal(subOrder.Total, completed.Total);

        // OrderCancelledDomainEvent payload & CancelLine on already cancelled order
        SubOrder toCancel = CreatePlacedSubOrder();
        toCancel.ClearDomainEvents();
        Assert.True(toCancel.Cancel("Changed mind", _clock).IsSuccess);
        OrderCancelledDomainEvent cancelled = Assert.IsType<OrderCancelledDomainEvent>(Assert.Single(toCancel.DomainEvents));
        Assert.Equal(toCancel.Id, cancelled.SubOrderId);
        Assert.Equal(toCancel.OrderGroupId, cancelled.OrderGroupId);
        Assert.Equal(toCancel.BuyerId, cancelled.BuyerId);
        Assert.Equal(toCancel.StoreId, cancelled.StoreId);
        Assert.Equal(toCancel.Total, cancelled.RefundableAmount);
        Assert.Equal("Changed mind", cancelled.Reason);
        Assert.Equal(SubOrderErrors.AlreadyCancelled, toCancel.CancelLine(toCancel.Lines[0].Id, "Again", _clock).Error);

        // Place line-level validation (bad skuId, blank skuCode, gross mismatch) & PriceSnapshot edge cases
        Guid storeId = Guid.CreateVersion7();
        Money unit = Money.FromMinorUnits(5_000, Currency.Egp).Value;
        Quantity qty1 = Quantity.CreatePositive(1).Value;
        PriceSnapshot snap1 = PriceSnapshot.Create(unit, qty1, Money.Zero(Currency.Egp), 0m, Money.Zero(Currency.Egp), 0.10m, _clock.GetUtcNow()).Value;
        Assert.Equal(SubOrderErrors.InvalidSkuId, SubOrder.Place(OrderGroupId.New(_clock), Guid.CreateVersion7(), storeId, CreateValidAddress(), Money.Zero(Currency.Egp), [new OrderLineInput(storeId, Guid.Empty, "SKU", qty1, snap1)], _clock).Error);
        Assert.Equal(SubOrderErrors.InvalidSkuCode, SubOrder.Place(OrderGroupId.New(_clock), Guid.CreateVersion7(), storeId, CreateValidAddress(), Money.Zero(Currency.Egp), [new OrderLineInput(storeId, Guid.CreateVersion7(), " ", qty1, snap1)], _clock).Error);
        Assert.Equal(SubOrderErrors.LineGrossMismatch, SubOrder.Place(OrderGroupId.New(_clock), Guid.CreateVersion7(), storeId, CreateValidAddress(), Money.Zero(Currency.Egp), [new OrderLineInput(storeId, Guid.CreateVersion7(), "SKU", Quantity.CreatePositive(2).Value, snap1)], _clock).Error);
        Assert.True(PriceSnapshot.Create(unit, Quantity.Zero, Money.Zero(Currency.Egp), 0m, Money.Zero(Currency.Egp), 0.1m, _clock.GetUtcNow()).IsFailure);
        Assert.True(PriceSnapshot.CreateFromAmounts(unit, unit, Money.FromMinorUnits(6_000, Currency.Egp).Value, Money.Zero(Currency.Egp), 0m, Money.Zero(Currency.Egp), 0.1m, _clock.GetUtcNow()).IsFailure);
        Assert.True(PriceSnapshot.CreateFromAmounts(unit, unit, Money.Zero(Currency.Egp), unit, 0.14m, Money.FromMinorUnits(6_000, Currency.Egp).Value, 0.1m, _clock.GetUtcNow()).IsFailure);
    }

    private SubOrder CreatePlacedSubOrder(long shippingMinorUnits = 0, long[]? lineUnitPrices = null)
    {
        Guid storeId = Guid.CreateVersion7();
        long[] prices = lineUnitPrices ?? [10_000];
        List<OrderLineInput> inputs = [.. prices.Select(p => CreateLineInput(storeId, p))];

        Result<SubOrder> result = SubOrder.Place(
            OrderGroupId.New(_clock),
            Guid.CreateVersion7(),
            storeId,
            CreateValidAddress(),
            Money.FromMinorUnits(shippingMinorUnits, Currency.Egp).Value,
            inputs,
            _clock);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Description : string.Empty);
        return result.Value;
    }

    private SubOrder CreateSubOrderInState(SubOrderStatus state)
    {
        SubOrder subOrder = CreatePlacedSubOrder();
        if (state == SubOrderStatus.Placed)
        {
            return subOrder;
        }

        if (state == SubOrderStatus.Cancelled)
        {
            Assert.True(subOrder.Cancel("Setup", _clock).IsSuccess);
            return subOrder;
        }

        Assert.True(subOrder.Confirm(_clock).IsSuccess);
        if (state == SubOrderStatus.Confirmed)
        {
            return subOrder;
        }

        Assert.True(subOrder.Pack(_clock).IsSuccess);
        if (state == SubOrderStatus.Packed)
        {
            return subOrder;
        }

        Assert.True(subOrder.MarkShipped(Guid.CreateVersion7(), _clock).IsSuccess);
        if (state == SubOrderStatus.Shipped)
        {
            return subOrder;
        }

        if (state is SubOrderStatus.ReturnedToSender or SubOrderStatus.Refunded)
        {
            Assert.True(subOrder.MarkReturnedToSender(_clock).IsSuccess);
            if (state == SubOrderStatus.Refunded)
            {
                Assert.True(subOrder.MarkRefunded(_clock).IsSuccess);
            }

            return subOrder;
        }

        Assert.True(subOrder.MarkDelivered(_clock).IsSuccess);
        if (state == SubOrderStatus.Delivered)
        {
            return subOrder;
        }

        if (state == SubOrderStatus.Completed)
        {
            _clock.Advance(TimeSpan.FromDays(14));
            Assert.True(subOrder.CloseReturnWindow(_clock).IsSuccess);
            return subOrder;
        }

        Assert.True(subOrder.RequestReturn(_clock).IsSuccess);
        if (state == SubOrderStatus.Returned)
        {
            Assert.True(subOrder.MarkReturned(_clock).IsSuccess);
        }

        return subOrder;
    }

    private OrderLineInput CreateLineInput(Guid storeId, long unitPriceMinorUnits, int qty = 1)
    {
        Money unitPrice = Money.FromMinorUnits(unitPriceMinorUnits, Currency.Egp).Value;
        Quantity quantity = Quantity.CreatePositive(qty).Value;
        long gross = unitPriceMinorUnits * qty;
        Money tax = Money.FromMinorUnits(Money.RoundBankers(gross * 0.14m / 1.14m), Currency.Egp).Value;
        PriceSnapshot snapshot = PriceSnapshot.Create(
            unitPrice,
            quantity,
            Money.Zero(Currency.Egp),
            0.14m,
            tax,
            0.10m,
            _clock.GetUtcNow()).Value;

        return new OrderLineInput(storeId, Guid.CreateVersion7(), "SKU-001", quantity, snapshot);
    }

    private static Address CreateValidAddress() =>
        Address.Create("Mona Ali", "+201009876543", "10 Nile Corniche", null, "Cairo", "EG-C").Value;
}
