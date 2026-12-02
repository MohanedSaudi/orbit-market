using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Carts;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Checkout.Events;
using Orbit.Modules.Ordering.Domain.Orders;

namespace Orbit.Modules.Ordering.Domain.Tests;

public sealed class OrderGroupSagaTests
{
    private readonly FakeTimeProvider _clock = new();

    [Fact]
    public void HappyPath_ExecutesEachSagaStepOnceAndRaisesPlacedEvent()
    {
        OrderGroup group = StartOrderGroup();

        Assert.Equal(CheckoutStep.Started, group.Step);
        Assert.Equal(_clock.GetUtcNow().Add(CheckoutPolicy.DefaultReservationTtl), group.ExpiresAt);
        Assert.Single(group.DomainEvents, e => e is CheckoutStartedDomainEvent);

        PriceSnapshotId snapshotId = PriceSnapshotId.New(_clock);
        Money grandTotal = Money.FromMinorUnits(45_000, Currency.Egp).Value;
        Assert.True(group.RecordPricing(snapshotId, grandTotal, "SAVE20", _clock).IsSuccess);
        Assert.Equal(CheckoutStep.Priced, group.Step);
        Assert.Equal(snapshotId, group.PriceSnapshotId);
        Assert.Equal("SAVE20", group.CouponCode);

        Guid[] reservations = [Guid.CreateVersion7(), Guid.CreateVersion7()];
        Assert.True(group.RecordStockReserved(reservations, _clock).IsSuccess);
        Assert.Equal(CheckoutStep.StockReserved, group.Step);
        Assert.Equal(2, group.ReservationIds.Count);

        Guid paymentIntentId = Guid.CreateVersion7();
        Assert.True(group.RecordPaymentInitiated(paymentIntentId, _clock).IsSuccess);
        Assert.Equal(CheckoutStep.PaymentInitiated, group.Step);
        Assert.Equal(paymentIntentId, group.PaymentIntentId);

        SubOrderId[] subOrders = [SubOrderId.New(_clock), SubOrderId.New(_clock)];
        Assert.True(group.Complete(subOrders, _clock).IsSuccess);
        Assert.Equal(CheckoutStep.Completed, group.Step);
        Assert.Equal(2, group.SubOrderIds.Count);
        Assert.Contains(group.DomainEvents, e => e is OrderGroupPlacedDomainEvent);
    }

    [Fact]
    public void ForwardSteps_CannotRunTwiceOrOutOfOrder()
    {
        OrderGroup group = StartOrderGroup();
        PriceSnapshotId snapshotId = PriceSnapshotId.New(_clock);
        Money total = Money.FromMinorUnits(10_000, Currency.Egp).Value;

        // Skipping Pricing fails
        Assert.Equal(ErrorType.Conflict, group.RecordStockReserved([Guid.CreateVersion7()], _clock).Error.Type);
        Assert.Equal(ErrorType.Conflict, group.RecordPaymentInitiated(Guid.CreateVersion7(), _clock).Error.Type);
        Assert.Equal(ErrorType.Conflict, group.Complete([SubOrderId.New(_clock)], _clock).Error.Type);

        // Pricing once succeeds; twice fails with StepAlreadyExecuted
        Assert.True(group.RecordPricing(snapshotId, total, null, _clock).IsSuccess);
        Result dupPricing = group.RecordPricing(snapshotId, total, null, _clock);
        Assert.True(dupPricing.IsFailure);
        Assert.Equal(CheckoutErrors.StepAlreadyExecuted(CheckoutStep.Priced), dupPricing.Error);

        // StockReserved once succeeds; twice fails
        Assert.True(group.RecordStockReserved([Guid.CreateVersion7()], _clock).IsSuccess);
        Result dupStock = group.RecordStockReserved([Guid.CreateVersion7()], _clock);
        Assert.Equal(CheckoutErrors.StepAlreadyExecuted(CheckoutStep.StockReserved), dupStock.Error);

        // PaymentInitiated once succeeds; twice fails
        Assert.True(group.RecordPaymentInitiated(Guid.CreateVersion7(), _clock).IsSuccess);
        Result dupPayment = group.RecordPaymentInitiated(Guid.CreateVersion7(), _clock);
        Assert.Equal(CheckoutErrors.StepAlreadyExecuted(CheckoutStep.PaymentInitiated), dupPayment.Error);

        // Complete once succeeds; twice fails
        Assert.True(group.Complete([SubOrderId.New(_clock)], _clock).IsSuccess);
        Result dupComplete = group.Complete([SubOrderId.New(_clock)], _clock);
        Assert.Equal(CheckoutErrors.StepAlreadyExecuted(CheckoutStep.Completed), dupComplete.Error);
    }

    [Fact]
    public void Complete_AfterExpiration_ReturnsExpiredConflict()
    {
        OrderGroup group = StartOrderGroup();
        Assert.True(group.RecordPricing(PriceSnapshotId.New(_clock), Money.FromMinorUnits(10_000, Currency.Egp).Value, null, _clock).IsSuccess);
        Assert.True(group.RecordStockReserved([Guid.CreateVersion7()], _clock).IsSuccess);
        Assert.True(group.RecordPaymentInitiated(Guid.CreateVersion7(), _clock).IsSuccess);

        _clock.Advance(TimeSpan.FromMinutes(11));
        Assert.True(group.IsExpired(_clock));

        Result result = group.Complete([SubOrderId.New(_clock)], _clock);
        Assert.True(result.IsFailure);
        Assert.Equal(CheckoutErrors.Expired, result.Error);
        Assert.Equal(CheckoutStep.PaymentInitiated, group.Step);
    }

    [Fact]
    public void RejectBeforeReservation_TransitionsToRejectedAndIsIdempotent()
    {
        OrderGroup group = StartOrderGroup();
        Assert.True(group.RecordPricing(PriceSnapshotId.New(_clock), Money.FromMinorUnits(10_000, Currency.Egp).Value, null, _clock).IsSuccess);
        group.ClearDomainEvents();

        Assert.False(CheckoutPolicy.RequiresStockRelease(group));
        Assert.False(CheckoutPolicy.RequiresPaymentVoid(group));

        Assert.True(group.RejectBeforeReservation("Insufficient stock", _clock).IsSuccess);
        Assert.Equal(CheckoutStep.Rejected, group.Step);
        Assert.Single(group.DomainEvents, e => e is OrderGroupRejectedDomainEvent);

        // Second call is idempotent and does not raise another event
        Assert.True(group.RejectBeforeReservation("Insufficient stock", _clock).IsSuccess);
        Assert.Single(group.DomainEvents, e => e is OrderGroupRejectedDomainEvent);
    }

    [Fact]
    public void Compensation_AllStepsAreIdempotentAndEmitRejectedEventOnce()
    {
        OrderGroup group = StartOrderGroup();
        Assert.True(group.RecordPricing(PriceSnapshotId.New(_clock), Money.FromMinorUnits(25_000, Currency.Egp).Value, "PROMO10", _clock).IsSuccess);
        Assert.True(group.RecordStockReserved([Guid.CreateVersion7()], _clock).IsSuccess);
        Assert.True(group.RecordPaymentInitiated(Guid.CreateVersion7(), _clock).IsSuccess);
        group.ClearDomainEvents();

        // BeginCompensation is idempotent
        Assert.True(group.BeginCompensation("3DS timed out", isExpired: true, _clock).IsSuccess);
        Assert.Equal(CheckoutStep.Compensating, group.Step);
        Assert.True(group.BeginCompensation("3DS timed out", isExpired: true, _clock).IsSuccess);

        // Policy requires stock release, coupon reversion, and payment void
        Assert.True(CheckoutPolicy.RequiresStockRelease(group));
        Assert.True(CheckoutPolicy.RequiresCouponReversion(group));
        Assert.True(CheckoutPolicy.RequiresPaymentVoid(group));
        Assert.False(CheckoutPolicy.IsCompensationComplete(group));

        // Finalizing before all compensations complete fails
        Assert.Equal(CheckoutErrors.CompensationIncomplete, group.FinalizeCompensation(_clock).Error);

        // Recording each compensation twice is idempotent
        Assert.True(group.RecordStockReleased(_clock).IsSuccess);
        Assert.True(group.RecordStockReleased(_clock).IsSuccess);
        Assert.False(CheckoutPolicy.RequiresStockRelease(group));

        Assert.True(group.RecordCouponReverted(_clock).IsSuccess);
        Assert.True(group.RecordCouponReverted(_clock).IsSuccess);
        Assert.False(CheckoutPolicy.RequiresCouponReversion(group));

        Assert.True(group.RecordPaymentVoided(_clock).IsSuccess);
        Assert.True(group.RecordPaymentVoided(_clock).IsSuccess);
        Assert.False(CheckoutPolicy.RequiresPaymentVoid(group));
        Assert.True(CheckoutPolicy.IsCompensationComplete(group));

        // Finalize transitions to Expired and emits OrderGroupRejectedDomainEvent strictly once
        Assert.True(group.FinalizeCompensation(_clock).IsSuccess);
        Assert.Equal(CheckoutStep.Expired, group.Step);
        Assert.Single(group.DomainEvents, e => e is OrderGroupRejectedDomainEvent);

        // Calling Finalize or BeginCompensation again is idempotent
        Assert.True(group.FinalizeCompensation(_clock).IsSuccess);
        Assert.True(group.BeginCompensation("Duplicate", isExpired: true, _clock).IsSuccess);
        Assert.Single(group.DomainEvents, e => e is OrderGroupRejectedDomainEvent);
    }

    [Fact]
    public void BeginCompensation_OnCompletedSaga_ReturnsConflict()
    {
        OrderGroup group = StartOrderGroup();
        Assert.True(group.RecordPricing(PriceSnapshotId.New(_clock), Money.FromMinorUnits(10_000, Currency.Egp).Value, null, _clock).IsSuccess);
        Assert.True(group.RecordStockReserved([Guid.CreateVersion7()], _clock).IsSuccess);
        Assert.True(group.RecordPaymentInitiated(Guid.CreateVersion7(), _clock).IsSuccess);
        Assert.True(group.Complete([SubOrderId.New(_clock)], _clock).IsSuccess);

        Result comp = group.BeginCompensation("Late failure", isExpired: false, _clock);

        Assert.True(comp.IsFailure);
        Assert.Equal(CheckoutErrors.CannotCompensateCompleted, comp.Error);
    }

    [Fact]
    public void StartAndStepInputs_ValidateRequiredArguments()
    {
        Address address = Address.Create("Omar", "+201001112233", "5 Zamalek", null, "Cairo", "EG-C").Value;
        CartId cartId = CartId.New(_clock);

        Assert.Equal(CheckoutErrors.InvalidBuyerId, OrderGroup.Start(Guid.Empty, cartId, address, "key-1", Currency.Egp, _clock).Error);
        Assert.Equal(CheckoutErrors.IdempotencyKeyRequired, OrderGroup.Start(Guid.CreateVersion7(), cartId, address, " ", Currency.Egp, _clock).Error);
        Assert.Equal(CheckoutErrors.InvalidReservationTtl, OrderGroup.Start(Guid.CreateVersion7(), cartId, address, "key-1", Currency.Egp, _clock, TimeSpan.Zero).Error);

        OrderGroup group = StartOrderGroup();
        Assert.Equal(
            CheckoutErrors.CurrencyMismatch,
            group.RecordPricing(PriceSnapshotId.New(_clock), Money.FromMinorUnits(5_000, Currency.Sar).Value, null, _clock).Error);

        Assert.True(group.RecordPricing(PriceSnapshotId.New(_clock), Money.FromMinorUnits(5_000, Currency.Egp).Value, null, _clock).IsSuccess);
        Assert.Equal(CheckoutErrors.EmptyReservations, group.RecordStockReserved([], _clock).Error);

        Assert.True(group.RecordStockReserved([Guid.CreateVersion7()], _clock).IsSuccess);
        Assert.Equal(CheckoutErrors.InvalidPaymentIntentId, group.RecordPaymentInitiated(Guid.Empty, _clock).Error);

        Assert.True(group.RecordPaymentInitiated(Guid.CreateVersion7(), _clock).IsSuccess);
        Assert.Equal(CheckoutErrors.EmptySubOrders, group.Complete([], _clock).Error);
    }

    [Fact]
    public void Compensation_EdgeCasesAndDomainEventPayloads_AreValidated()
    {
        OrderGroup group = StartOrderGroup();
        CheckoutStartedDomainEvent startedEvt = Assert.IsType<CheckoutStartedDomainEvent>(Assert.Single(group.DomainEvents));
        Assert.Equal(group.Id, startedEvt.OrderGroupId);
        Assert.Equal(group.BuyerId, startedEvt.BuyerId);
        Assert.Equal(group.CartId, startedEvt.CartId);
        Assert.Equal(group.ExpiresAt, startedEvt.ExpiresAt);
        Assert.Equal(group.Id, OrderGroupId.From(group.Id.Value));

        // Recording compensation steps before BeginCompensation fails
        Assert.Equal(CheckoutErrors.CompensationNotStarted, group.RecordStockReleased(_clock).Error);
        Assert.Equal(CheckoutErrors.CompensationNotStarted, group.RecordCouponReverted(_clock).Error);
        Assert.Equal(CheckoutErrors.CompensationNotStarted, group.RecordPaymentVoided(_clock).Error);
        Assert.Equal(CheckoutErrors.CompensationNotStarted, group.FinalizeCompensation(_clock).Error);

        // Blank reasons rejected
        Assert.Equal(CheckoutErrors.ReasonRequired, group.RejectBeforeReservation(" ", _clock).Error);
        Assert.Equal(CheckoutErrors.ReasonRequired, group.BeginCompensation(" ", isExpired: false, _clock).Error);

        Assert.True(group.RecordPricing(PriceSnapshotId.New(_clock), Money.FromMinorUnits(15_000, Currency.Egp).Value, null, _clock).IsSuccess);
        Assert.True(group.RecordStockReserved([Guid.CreateVersion7()], _clock).IsSuccess);

        // Cannot RejectBeforeReservation once stock is reserved
        Assert.Equal(ErrorType.Conflict, group.RejectBeforeReservation("Too late", _clock).Error.Type);

        // Compensating non-expired failure transitions to Rejected
        group.ClearDomainEvents();
        Assert.True(group.BeginCompensation("Card declined", isExpired: false, _clock).IsSuccess);
        Assert.True(group.RecordStockReleased(_clock).IsSuccess);
        Assert.True(group.FinalizeCompensation(_clock).IsSuccess);
        Assert.Equal(CheckoutStep.Rejected, group.Step);

        OrderGroupRejectedDomainEvent rejectedEvt = Assert.IsType<OrderGroupRejectedDomainEvent>(Assert.Single(group.DomainEvents));
        Assert.Equal(group.Id, rejectedEvt.OrderGroupId);
        Assert.Equal(group.BuyerId, rejectedEvt.BuyerId);
        Assert.False(rejectedEvt.IsExpired);
        Assert.Equal("Card declined", rejectedEvt.Reason);

        // Idempotent compensation calls after already finalized return Success
        Assert.True(group.RecordStockReleased(_clock).IsSuccess);
        Assert.True(group.RecordCouponReverted(_clock).IsSuccess);
        Assert.True(group.RecordPaymentVoided(_clock).IsSuccess);
    }

    [Fact]
    public void OrderGroupPlacedEvent_ContainsFullSagaDetails()
    {
        OrderGroup group = StartOrderGroup();
        Guid resId = Guid.CreateVersion7();
        Guid payId = Guid.CreateVersion7();
        SubOrderId subId = SubOrderId.New(_clock);

        Assert.True(group.RecordPricing(PriceSnapshotId.New(_clock), Money.FromMinorUnits(20_000, Currency.Egp).Value, "VIP10", _clock).IsSuccess);
        Assert.True(group.RecordStockReserved([resId], _clock).IsSuccess);
        Assert.True(group.RecordPaymentInitiated(payId, _clock).IsSuccess);
        group.ClearDomainEvents();
        Assert.True(group.Complete([subId], _clock).IsSuccess);

        OrderGroupPlacedDomainEvent placed = Assert.IsType<OrderGroupPlacedDomainEvent>(Assert.Single(group.DomainEvents));
        Assert.Equal(group.Id, placed.OrderGroupId);
        Assert.Equal(group.BuyerId, placed.BuyerId);
        Assert.Equal(payId, placed.PaymentIntentId);
        Assert.Equal("VIP10", placed.CouponCode);
        Assert.Equal(20_000, placed.GrandTotal.MinorUnits);
        Assert.Equal([resId], placed.ReservationIds);
        Assert.Equal([subId], placed.SubOrderIds);
    }

    [Fact]
    public void RecordPricing_FreezesPricingSnapshotAndValidatesLines()
    {
        OrderGroup group = StartOrderGroup();
        Guid storeA = Guid.CreateVersion7();
        Guid storeB = Guid.CreateVersion7();

        CheckoutPricingSnapshot snapshot = new(
            PricedAt: _clock.GetUtcNow(),
            CurrencyCode: "EGP",
            Lines:
            [
                new CheckoutSnapshotLine(
                    Guid.CreateVersion7(),
                    storeA,
                    "SKU-A1",
                    2,
                    10_000,
                    20_000,
                    0,
                    20_000,
                    0.14m,
                    2_456,
                    0.10m,
                    "EGP"),
                new CheckoutSnapshotLine(
                    Guid.CreateVersion7(),
                    storeB,
                    "SKU-B1",
                    1,
                    15_000,
                    15_000,
                    0,
                    15_000,
                    0.14m,
                    1_842,
                    0.10m,
                    "EGP"),
            ],
            VendorShippings:
            [
                new CheckoutVendorShipping(storeA, 5_000, "EGP"),
                new CheckoutVendorShipping(storeB, 5_000, "EGP"),
            ]);

        Result result = group.RecordPricing(
            PriceSnapshotId.New(_clock),
            Money.FromMinorUnits(45_000, Currency.Egp).Value,
            couponCode: null,
            _clock,
            snapshot);

        Assert.True(result.IsSuccess);
        Assert.NotNull(group.PricingSnapshot);
        Assert.Equal(2, group.PricingSnapshot.Lines.Count);
        Assert.Equal(2, group.PricingSnapshot.VendorShippings.Count);
        Assert.Equal(5_000, group.PricingSnapshot.GetShippingFeeMinorUnits(storeA));
        Assert.Equal(0, group.PricingSnapshot.GetShippingFeeMinorUnits(Guid.CreateVersion7()));
    }

    private OrderGroup StartOrderGroup()
    {
        Address address = Address.Create("Omar", "+201001112233", "5 Zamalek", null, "Cairo", "EG-C").Value;
        Result<OrderGroup> result = OrderGroup.Start(
            Guid.CreateVersion7(),
            CartId.New(_clock),
            address,
            "idem-" + Guid.CreateVersion7(),
            Currency.Egp,
            _clock);

        Assert.True(result.IsSuccess);
        return result.Value;
    }
}
