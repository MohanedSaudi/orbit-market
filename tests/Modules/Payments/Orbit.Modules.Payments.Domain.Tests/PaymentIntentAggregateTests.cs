using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.PaymentIntents;
using Orbit.Modules.Payments.Domain.PaymentIntents.Events;

namespace Orbit.Modules.Payments.Domain.Tests;

public sealed class PaymentIntentAggregateTests
{
    private static readonly DateTimeOffset BaseUtc = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    private static Money Egp(long piastres) => Money.FromMinorUnits(piastres, Currency.Egp).Value;

    private static ProviderReference PaymobRef(string txId = "paymob-tx-1001") =>
        ProviderReference.Create("Paymob", txId).Value;

    [Fact]
    public void Create_WithValidInputs_InitializesPendingIntentWithZeroCounters()
    {
        FakeTimeProvider clock = new(BaseUtc);
        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();

        Result<PaymentIntent> result = PaymentIntent.Create(
            orderGroupId,
            buyerId,
            Egp(25_000),
            PaymentMethod.Meeza,
            CaptureMode.CaptureAtCheckout,
            "idem-pi-001",
            clock);

        Assert.True(result.IsSuccess);
        PaymentIntent intent = result.Value;
        Assert.Equal(orderGroupId, intent.OrderGroupId);
        Assert.Equal(buyerId, intent.BuyerId);
        Assert.Equal(PaymentStatus.Pending, intent.Status);
        Assert.Equal(CaptureMode.CaptureAtCheckout, intent.CaptureMode);
        Assert.Equal(PaymentMethod.Meeza, intent.PaymentMethod);
        Assert.Equal(Egp(25_000), intent.Amount);
        Assert.Equal(Money.Zero(Currency.Egp), intent.AuthorizedAmount);
        Assert.Equal(Money.Zero(Currency.Egp), intent.CapturedAmount);
        Assert.Equal(Money.Zero(Currency.Egp), intent.RefundedAmount);
        Assert.Equal(Egp(25_000), intent.RemainingCapturableAmount);
        Assert.Equal(Money.Zero(Currency.Egp), intent.RemainingRefundableAmount);
        Assert.Equal(BaseUtc, intent.CreatedAt);
    }

    [Theory]
    [InlineData(0)]
    public void Create_WithZeroAmount_ReturnsInvalidAmount(long minorUnits)
    {
        FakeTimeProvider clock = new(BaseUtc);

        Result<PaymentIntent> result = PaymentIntent.Create(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Egp(minorUnits),
            PaymentMethod.Card,
            CaptureMode.AuthThenCapture,
            "idem-zero",
            clock);

        Assert.True(result.IsFailure);
        Assert.Equal(PaymentErrors.InvalidAmount, result.Error);
    }

    [Fact]
    public void Create_WithInvalidIdentifiers_ReturnsValidationErrors()
    {
        FakeTimeProvider clock = new(BaseUtc);

        Assert.Equal(
            PaymentErrors.InvalidOrderGroupId,
            PaymentIntent.Create(Guid.Empty, Guid.CreateVersion7(), Egp(1_000), PaymentMethod.Card, CaptureMode.AuthThenCapture, "k1", clock).Error);

        Assert.Equal(
            PaymentErrors.InvalidBuyerId,
            PaymentIntent.Create(Guid.CreateVersion7(), Guid.Empty, Egp(1_000), PaymentMethod.Card, CaptureMode.AuthThenCapture, "k1", clock).Error);

        Assert.Equal(
            PaymentErrors.InvalidIdempotencyKey,
            PaymentIntent.Create(Guid.CreateVersion7(), Guid.CreateVersion7(), Egp(1_000), PaymentMethod.Card, CaptureMode.AuthThenCapture, "  ", clock).Error);
    }

    [Fact]
    public void CaptureAtCheckout_CapturesDirectlyFromPendingIntoEscrow()
    {
        FakeTimeProvider clock = new(BaseUtc);
        PaymentIntent intent = PaymentIntent.Create(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Egp(15_000),
            PaymentMethod.MobileWallet,
            CaptureMode.CaptureAtCheckout,
            "idem-direct-capture",
            clock).Value;

        clock.Advance(TimeSpan.FromSeconds(15));
        Result capture = intent.Capture(Egp(15_000), PaymobRef("tx-wallet-1"), clock);

        Assert.True(capture.IsSuccess);
        Assert.Equal(PaymentStatus.Captured, intent.Status);
        Assert.Equal(Egp(15_000), intent.AuthorizedAmount);
        Assert.Equal(Egp(15_000), intent.CapturedAmount);
        Assert.Equal(Money.Zero(Currency.Egp), intent.RemainingCapturableAmount);
        Assert.Equal(Egp(15_000), intent.RemainingRefundableAmount);
        Assert.Equal(BaseUtc.AddSeconds(15), intent.CapturedAt);

        PaymentCapturedDomainEvent ev = Assert.Single(intent.DomainEvents.OfType<PaymentCapturedDomainEvent>());
        Assert.Equal(intent.Id, ev.PaymentIntentId);
        Assert.Equal(Egp(15_000), ev.CapturedAmount);
        Assert.Equal(Egp(15_000), ev.TotalCapturedAmount);
    }

    [Fact]
    public void AuthThenCapture_DirectCaptureFromPending_ReturnsInvalidStatusTransition()
    {
        FakeTimeProvider clock = new(BaseUtc);
        PaymentIntent intent = PaymentIntent.Create(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Egp(10_000),
            PaymentMethod.Card,
            CaptureMode.AuthThenCapture,
            "idem-auth-required",
            clock).Value;

        Result capture = intent.Capture(Egp(10_000), PaymobRef(), clock);

        Assert.True(capture.IsFailure);
        Assert.Equal(ErrorType.Conflict, capture.Error.Type);
        Assert.Equal("Payments.InvalidStatusTransition", capture.Error.Code);
    }

    [Fact]
    public void AuthThenCapture_SupportsPartialCapturesUpToAuthorizedAmount()
    {
        FakeTimeProvider clock = new(BaseUtc);
        PaymentIntent intent = PaymentIntent.Create(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Egp(10_000),
            PaymentMethod.Card,
            CaptureMode.AuthThenCapture,
            "idem-partial-cap",
            clock).Value;

        Assert.True(intent.Authorize(PaymobRef("auth-1"), clock).IsSuccess);
        Assert.Equal(PaymentStatus.Authorized, intent.Status);
        Assert.Single(intent.DomainEvents.OfType<PaymentAuthorizedDomainEvent>());

        Assert.True(intent.Capture(Egp(4_000), PaymobRef("cap-1"), clock).IsSuccess);
        Assert.Equal(PaymentStatus.PartiallyCaptured, intent.Status);
        Assert.Equal(Egp(4_000), intent.CapturedAmount);
        Assert.Equal(Egp(6_000), intent.RemainingCapturableAmount);

        Result excessCapture = intent.Capture(Egp(6_001), PaymobRef("cap-too-much"), clock);
        Assert.True(excessCapture.IsFailure);
        Assert.Equal(PaymentErrors.CaptureExceedsAuthorized, excessCapture.Error);

        Assert.True(intent.Capture(Egp(6_000), PaymobRef("cap-2"), clock).IsSuccess);
        Assert.Equal(PaymentStatus.Captured, intent.Status);
        Assert.Equal(Egp(10_000), intent.CapturedAmount);
    }

    [Fact]
    public void Refund_ExceedingCapturedTotal_ReturnsRefundExceedsCapture()
    {
        FakeTimeProvider clock = new(BaseUtc);
        PaymentIntent intent = PaymentIntent.Create(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Egp(10_000),
            PaymentMethod.Card,
            CaptureMode.AuthThenCapture,
            "idem-refund-guard",
            clock).Value;

        Assert.True(intent.Authorize(PaymobRef("auth-1"), clock).IsSuccess);

        // Refunding before any capture exceeds captured total (0).
        Result refundBeforeCapture = intent.Refund(Egp(1), "Buyer cancelled", null, clock);
        Assert.True(refundBeforeCapture.IsFailure);
        Assert.Equal(PaymentErrors.RefundExceedsCapture, refundBeforeCapture.Error);

        // Partially capture 60 EGP.
        Assert.True(intent.Capture(Egp(6_000), PaymobRef("cap-1"), clock).IsSuccess);

        // Single refund exceeding captured total (60.01 EGP > 60 EGP) fails.
        Result singleExcess = intent.Refund(Egp(6_001), "Return completed", null, clock);
        Assert.True(singleExcess.IsFailure);
        Assert.Equal(PaymentErrors.RefundExceedsCapture, singleExcess.Error);

        // Partial refund of 40 EGP succeeds.
        Result firstRefund = intent.Refund(Egp(4_000), "Line 1 returned", PaymobRef("ref-1"), clock);
        Assert.True(firstRefund.IsSuccess);
        Assert.Equal(PaymentStatus.PartiallyRefunded, intent.Status);
        Assert.Equal(Egp(4_000), intent.RefundedAmount);
        Assert.Equal(Egp(2_000), intent.RemainingRefundableAmount);

        // Cumulative partial refund exceeding remaining captured total (20.01 EGP > 20 EGP) fails.
        Result cumulativeExcess = intent.Refund(Egp(2_001), "Line 2 returned", null, clock);
        Assert.True(cumulativeExcess.IsFailure);
        Assert.Equal(PaymentErrors.RefundExceedsCapture, cumulativeExcess.Error);

        // Exact remaining refund of 20 EGP succeeds and transitions to Refunded.
        Result finalRefund = intent.Refund(Egp(2_000), "Line 2 returned", PaymobRef("ref-2"), clock);
        Assert.True(finalRefund.IsSuccess);
        Assert.Equal(PaymentStatus.Refunded, intent.Status);
        Assert.Equal(Egp(6_000), intent.RefundedAmount);
        Assert.Equal(2, intent.DomainEvents.OfType<RefundIssuedDomainEvent>().Count());

        // Any further refund after full refund still returns RefundExceedsCapture.
        Result extraRefund = intent.Refund(Egp(1), "Duplicate refund", null, clock);
        Assert.True(extraRefund.IsFailure);
        Assert.Equal(PaymentErrors.RefundExceedsCapture, extraRefund.Error);
    }

    [Fact]
    public void Refund_WithWrongCurrencyOrZeroAmountOrEmptyReason_ReturnsValidationError()
    {
        FakeTimeProvider clock = new(BaseUtc);
        PaymentIntent intent = PaymentIntent.Create(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Egp(5_000),
            PaymentMethod.Meeza,
            CaptureMode.CaptureAtCheckout,
            "idem-refund-val",
            clock).Value;
        Assert.True(intent.Capture(Egp(5_000), PaymobRef(), clock).IsSuccess);

        Assert.Equal(PaymentErrors.InvalidAmount, intent.Refund(Egp(0), "Reason", null, clock).Error);
        Assert.Equal(
            PaymentErrors.CurrencyMismatch,
            intent.Refund(Money.FromMinorUnits(100, Currency.Usd).Value, "Reason", null, clock).Error);
        Assert.Equal(PaymentErrors.RefundReasonRequired, intent.Refund(Egp(100), "  ", null, clock).Error);
    }

    [Fact]
    public void Void_FromAuthorizedSucceeds_AndVoidAfterCaptureReturnsConflict()
    {
        FakeTimeProvider clock = new(BaseUtc);
        PaymentIntent authorized = PaymentIntent.Create(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Egp(8_000),
            PaymentMethod.Card,
            CaptureMode.AuthThenCapture,
            "idem-void-ok",
            clock).Value;
        Assert.True(authorized.Authorize(PaymobRef("auth-ok"), clock).IsSuccess);

        Result voidResult = authorized.Void("Buyer cancelled before packing", clock);
        Assert.True(voidResult.IsSuccess);
        Assert.Equal(PaymentStatus.Voided, authorized.Status);
        Assert.Single(authorized.DomainEvents.OfType<PaymentVoidedDomainEvent>());

        // Terminal Voided intent rejects capture, refund, authorize, fail.
        Assert.Equal("Payments.InvalidStatusTransition", authorized.Capture(Egp(100), PaymobRef(), clock).Error.Code);
        Assert.Equal("Payments.InvalidStatusTransition", authorized.Refund(Egp(100), "Late", null, clock).Error.Code);
        Assert.Equal("Payments.InvalidStatusTransition", authorized.Authorize(PaymobRef(), clock).Error.Code);

        // Captured intent cannot be voided.
        PaymentIntent captured = PaymentIntent.Create(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Egp(8_000),
            PaymentMethod.Meeza,
            CaptureMode.CaptureAtCheckout,
            "idem-void-after-cap",
            clock).Value;
        Assert.True(captured.Capture(Egp(8_000), PaymobRef("cap-ok"), clock).IsSuccess);

        Result voidAfterCapture = captured.Void("Too late", clock);
        Assert.True(voidAfterCapture.IsFailure);
        Assert.Equal(PaymentErrors.VoidAfterCapture, voidAfterCapture.Error);
    }

    [Fact]
    public void Fail_FromPendingTransitionsToFailed_AndBlocksFurtherActions()
    {
        FakeTimeProvider clock = new(BaseUtc);
        PaymentIntent intent = PaymentIntent.Create(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Egp(3_000),
            PaymentMethod.Card,
            CaptureMode.AuthThenCapture,
            "idem-fail",
            clock).Value;

        Assert.Equal(PaymentErrors.FailureReasonRequired, intent.Fail(" ", null, clock).Error);

        Result failResult = intent.Fail("3DS authentication failed", PaymobRef("declined-1"), clock);
        Assert.True(failResult.IsSuccess);
        Assert.Equal(PaymentStatus.Failed, intent.Status);
        Assert.Equal("3DS authentication failed", intent.FailureReason);
        Assert.Single(intent.DomainEvents.OfType<PaymentFailedDomainEvent>());

        Assert.Equal("Payments.InvalidStatusTransition", intent.Authorize(PaymobRef(), clock).Error.Code);
        Assert.Equal("Payments.InvalidStatusTransition", intent.Void("Cancel", clock).Error.Code);
        Assert.Equal("Payments.InvalidStatusTransition", intent.Fail("Again", null, clock).Error.Code);
    }

    [Fact]
    public void Create_DefaultsToOrderCheckoutPurposeWithNullStoreId()
    {
        FakeTimeProvider clock = new(BaseUtc);

        Result<PaymentIntent> result = PaymentIntent.Create(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Egp(5_000),
            PaymentMethod.Card,
            CaptureMode.CaptureAtCheckout,
            "idem-default-purpose",
            clock);

        Assert.True(result.IsSuccess);
        Assert.Equal(PaymentPurpose.OrderCheckout, result.Value.Purpose);
        Assert.Null(result.Value.StoreId);
    }

    [Fact]
    public void Create_WithAdTopUpPurposeAndMissingOrEmptyStoreId_ReturnsInvalidStoreId()
    {
        FakeTimeProvider clock = new(BaseUtc);

        Result<PaymentIntent> missing = PaymentIntent.Create(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Egp(10_000),
            PaymentMethod.Card,
            CaptureMode.CaptureAtCheckout,
            "idem-adtopup-null-store",
            clock,
            PaymentPurpose.AdTopUp,
            storeId: null);

        Result<PaymentIntent> empty = PaymentIntent.Create(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Egp(10_000),
            PaymentMethod.Card,
            CaptureMode.CaptureAtCheckout,
            "idem-adtopup-empty-store",
            clock,
            PaymentPurpose.AdTopUp,
            storeId: Guid.Empty);

        Assert.True(missing.IsFailure);
        Assert.Equal(PaymentErrors.InvalidStoreId, missing.Error);
        Assert.True(empty.IsFailure);
        Assert.Equal(PaymentErrors.InvalidStoreId, empty.Error);
    }

    [Fact]
    public void Create_WithAdTopUpPurpose_CapturesAndRaisesAdTopUpPaymentCapturedDomainEventOnly()
    {
        FakeTimeProvider clock = new(BaseUtc);
        Guid topUpId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();

        Result<PaymentIntent> created = PaymentIntent.Create(
            topUpId,
            storeId,
            Egp(75_000),
            PaymentMethod.Card,
            CaptureMode.CaptureAtCheckout,
            "idem-adtopup-ok",
            clock,
            PaymentPurpose.AdTopUp,
            storeId);

        Assert.True(created.IsSuccess);
        PaymentIntent intent = created.Value;
        Assert.Equal(PaymentPurpose.AdTopUp, intent.Purpose);
        Assert.Equal(storeId, intent.StoreId);

        Result captured = intent.Capture(Egp(75_000), PaymobRef("tx-topup-1"), clock);

        Assert.True(captured.IsSuccess);
        Assert.Equal(PaymentStatus.Captured, intent.Status);
        Assert.Empty(intent.DomainEvents.OfType<PaymentCapturedDomainEvent>());
        AdTopUpPaymentCapturedDomainEvent ev = Assert.Single(intent.DomainEvents.OfType<AdTopUpPaymentCapturedDomainEvent>());
        Assert.Equal(intent.Id, ev.PaymentIntentId);
        Assert.Equal(topUpId, ev.TopUpId);
        Assert.Equal(storeId, ev.StoreId);
        Assert.Equal(Egp(75_000), ev.Amount);
    }

    [Fact]
    public void AuthThenCapture_AllowsCapturingRemainingAuthorizedAmount_AfterSiblingRefund()
    {
        FakeTimeProvider clock = new(BaseUtc);
        PaymentIntent intent = PaymentIntent.Create(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Egp(30_000),
            PaymentMethod.Card,
            CaptureMode.AuthThenCapture,
            "idem-multi-vendor-h01",
            clock).Value;

        Assert.True(intent.Authorize(PaymobRef("auth-mv-1"), clock).IsSuccess);

        // Vendor A ships (12,000) -> PartiallyCaptured.
        Assert.True(intent.Capture(Egp(12_000), PaymobRef("cap-a"), clock).IsSuccess);
        Assert.Equal(PaymentStatus.PartiallyCaptured, intent.Status);
        Assert.Equal(Egp(18_000), intent.RemainingCapturableAmount);

        // Vendor A is fully refunded before Vendor B ships -> Refunded, yet 18,000 remains capturable.
        Assert.True(intent.Refund(Egp(12_000), "Vendor A returned", PaymobRef("ref-a"), clock).IsSuccess);
        Assert.Equal(PaymentStatus.Refunded, intent.Status);
        Assert.Equal(Egp(18_000), intent.RemainingCapturableAmount);

        // Vendor B ships (18,000) -> capture must succeed and transition to PartiallyRefunded with 18,000 refundable.
        Result captureB = intent.Capture(Egp(18_000), PaymobRef("cap-b"), clock);
        Assert.True(captureB.IsSuccess);
        Assert.Equal(PaymentStatus.PartiallyRefunded, intent.Status);
        Assert.Equal(Egp(30_000), intent.CapturedAmount);
        Assert.Equal(Egp(12_000), intent.RefundedAmount);
        Assert.Equal(Money.Zero(Currency.Egp), intent.RemainingCapturableAmount);
        Assert.Equal(Egp(18_000), intent.RemainingRefundableAmount);
    }
}
