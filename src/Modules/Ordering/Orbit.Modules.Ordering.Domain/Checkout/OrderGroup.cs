using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Carts;
using Orbit.Modules.Ordering.Domain.Checkout.Events;
using Orbit.Modules.Ordering.Domain.Orders;

namespace Orbit.Modules.Ordering.Domain.Checkout;

internal sealed class OrderGroup : AggregateRoot<OrderGroupId>
{
    private List<Guid> StoredReservationIds { get; set; } = [];
    private List<SubOrderId> StoredSubOrderIds { get; set; } = [];

    private OrderGroup(
        OrderGroupId id,
        Guid buyerId,
        CartId cartId,
        Address shippingAddress,
        string idempotencyKey,
        Currency currency,
        DateTimeOffset now,
        TimeSpan reservationTtl)
        : base(id)
    {
        BuyerId = buyerId;
        CartId = cartId;
        ShippingAddress = shippingAddress;
        IdempotencyKey = idempotencyKey;
        Step = CheckoutStep.Started;
        Currency = currency;
        GrandTotal = Money.Zero(currency);
        StartedAt = now;
        ExpiresAt = now.Add(reservationTtl);
        UpdatedAt = now;
    }

    private OrderGroup()
    {
        CartId = null!;
        ShippingAddress = null!;
        IdempotencyKey = string.Empty;
        Currency = Currency.Egp;
        GrandTotal = Money.Zero(Currency.Egp);
    }

    public Guid BuyerId { get; private set; }

    public CartId CartId { get; private set; }

    public Address ShippingAddress { get; private set; }

    public string IdempotencyKey { get; private set; }

    public CheckoutStep Step { get; private set; }

    public Currency Currency { get; private set; }

    public Money GrandTotal { get; private set; }

    public PriceSnapshotId? PriceSnapshotId { get; private set; }

    public CheckoutPricingSnapshot? PricingSnapshot { get; private set; }

    public string? CouponCode { get; private set; }

    public Guid? PaymentIntentId { get; private set; }

    public DateTimeOffset StartedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? PricedAt { get; private set; }

    public DateTimeOffset? StockReservedAt { get; private set; }

    public DateTimeOffset? PaymentInitiatedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public DateTimeOffset? CompensationStartedAt { get; private set; }

    public DateTimeOffset? StockReleasedAt { get; private set; }

    public DateTimeOffset? CouponRevertedAt { get; private set; }

    public DateTimeOffset? PaymentVoidedAt { get; private set; }

    public DateTimeOffset? RejectedAt { get; private set; }

    public string? FailureReason { get; private set; }

    public bool IsExpiredFailure { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyList<Guid> ReservationIds => StoredReservationIds.AsReadOnly();

    public IReadOnlyList<SubOrderId> SubOrderIds => StoredSubOrderIds.AsReadOnly();

    public static Result<OrderGroup> Start(
        Guid buyerId,
        CartId cartId,
        Address shippingAddress,
        string idempotencyKey,
        Currency currency,
        TimeProvider timeProvider,
        TimeSpan? reservationTtl = null)
    {
        ArgumentNullException.ThrowIfNull(cartId);
        ArgumentNullException.ThrowIfNull(shippingAddress);
        ArgumentNullException.ThrowIfNull(currency);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (buyerId == Guid.Empty)
        {
            return CheckoutErrors.InvalidBuyerId;
        }

        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return CheckoutErrors.IdempotencyKeyRequired;
        }

        TimeSpan ttl = reservationTtl ?? CheckoutPolicy.DefaultReservationTtl;
        if (ttl <= TimeSpan.Zero)
        {
            return CheckoutErrors.InvalidReservationTtl;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        OrderGroup group = new(
            OrderGroupId.New(timeProvider),
            buyerId,
            cartId,
            shippingAddress,
            idempotencyKey.Trim(),
            currency,
            now,
            ttl);

        group.RaiseDomainEvent(new CheckoutStartedDomainEvent(
            group.Id,
            buyerId,
            cartId,
            group.ExpiresAt,
            timeProvider));

        return Result.Success(group);
    }

    public bool IsExpired(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        return Step == CheckoutStep.Expired || timeProvider.GetUtcNow() >= ExpiresAt;
    }

    public Result RecordPricing(
        PriceSnapshotId priceSnapshotId,
        Money grandTotal,
        string? couponCode,
        TimeProvider timeProvider,
        CheckoutPricingSnapshot? pricingSnapshot = null)
    {
        ArgumentNullException.ThrowIfNull(priceSnapshotId);
        ArgumentNullException.ThrowIfNull(grandTotal);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (PricedAt.HasValue)
        {
            return CheckoutErrors.StepAlreadyExecuted(CheckoutStep.Priced);
        }

        if (Step != CheckoutStep.Started)
        {
            return CheckoutErrors.InvalidStepTransition(Step, CheckoutStep.Priced);
        }

        if (grandTotal.Currency != Currency)
        {
            return CheckoutErrors.CurrencyMismatch;
        }

        if (pricingSnapshot is not null &&
            (!string.Equals(pricingSnapshot.CurrencyCode, Currency.Code, StringComparison.OrdinalIgnoreCase) ||
             pricingSnapshot.Lines.Count == 0))
        {
            return CheckoutErrors.InvalidPricingSnapshot;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        PriceSnapshotId = priceSnapshotId;
        PricingSnapshot = pricingSnapshot;
        GrandTotal = grandTotal;
        CouponCode = string.IsNullOrWhiteSpace(couponCode) ? null : couponCode.Trim().ToUpperInvariant();
        Step = CheckoutStep.Priced;
        PricedAt = now;
        UpdatedAt = now;
        return Result.Success();
    }

    public Result RecordStockReserved(
        IReadOnlyCollection<Guid> reservationIds,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(reservationIds);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (StockReservedAt.HasValue)
        {
            return CheckoutErrors.StepAlreadyExecuted(CheckoutStep.StockReserved);
        }

        if (Step != CheckoutStep.Priced)
        {
            return CheckoutErrors.InvalidStepTransition(Step, CheckoutStep.StockReserved);
        }

        List<Guid> validIds = [.. reservationIds.Where(id => id != Guid.Empty).Distinct()];
        if (validIds.Count == 0)
        {
            return CheckoutErrors.EmptyReservations;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        StoredReservationIds = validIds;
        Step = CheckoutStep.StockReserved;
        StockReservedAt = now;
        UpdatedAt = now;
        return Result.Success();
    }

    public Result RecordPaymentInitiated(Guid paymentIntentId, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (PaymentInitiatedAt.HasValue)
        {
            return CheckoutErrors.StepAlreadyExecuted(CheckoutStep.PaymentInitiated);
        }

        if (Step != CheckoutStep.StockReserved)
        {
            return CheckoutErrors.InvalidStepTransition(Step, CheckoutStep.PaymentInitiated);
        }

        if (paymentIntentId == Guid.Empty)
        {
            return CheckoutErrors.InvalidPaymentIntentId;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        PaymentIntentId = paymentIntentId;
        Step = CheckoutStep.PaymentInitiated;
        PaymentInitiatedAt = now;
        UpdatedAt = now;
        return Result.Success();
    }

    public Result Complete(IReadOnlyCollection<SubOrderId> subOrderIds, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(subOrderIds);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (CompletedAt.HasValue)
        {
            return CheckoutErrors.StepAlreadyExecuted(CheckoutStep.Completed);
        }

        if (Step != CheckoutStep.PaymentInitiated)
        {
            return CheckoutErrors.InvalidStepTransition(Step, CheckoutStep.Completed);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        if (now >= ExpiresAt)
        {
            return CheckoutErrors.Expired;
        }

        List<SubOrderId> distinctSubOrders = [.. subOrderIds.Where(id => id is not null).Distinct()];
        if (distinctSubOrders.Count == 0)
        {
            return CheckoutErrors.EmptySubOrders;
        }

        StoredSubOrderIds = distinctSubOrders;
        Step = CheckoutStep.Completed;
        CompletedAt = now;
        UpdatedAt = now;

        RaiseDomainEvent(new OrderGroupPlacedDomainEvent(
            Id,
            BuyerId,
            PaymentIntentId,
            CouponCode,
            GrandTotal,
            [.. StoredReservationIds],
            [.. StoredSubOrderIds],
            timeProvider,
            PricingSnapshot?.AppliedCouponId,
            PricingSnapshot?.AppliedCouponDiscountMinorUnits ?? 0L,
            PricingSnapshot?.AppliedPromotions));

        return Result.Success();
    }

    public Result RejectBeforeReservation(string reason, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Step == CheckoutStep.Rejected)
        {
            return Result.Success();
        }

        if (Step is not (CheckoutStep.Started or CheckoutStep.Priced))
        {
            return CheckoutErrors.InvalidStepTransition(Step, CheckoutStep.Rejected);
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return CheckoutErrors.ReasonRequired;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        string trimmedReason = reason.Trim();
        Step = CheckoutStep.Rejected;
        FailureReason = trimmedReason;
        RejectedAt = now;
        UpdatedAt = now;

        RaiseDomainEvent(new OrderGroupRejectedDomainEvent(Id, BuyerId, isExpired: false, trimmedReason, timeProvider));
        return Result.Success();
    }

    public Result BeginCompensation(string reason, bool isExpired, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Step == CheckoutStep.Completed)
        {
            return CheckoutErrors.CannotCompensateCompleted;
        }

        if (Step is CheckoutStep.Compensating or CheckoutStep.Rejected or CheckoutStep.Expired)
        {
            return Result.Success();
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return CheckoutErrors.ReasonRequired;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Step = CheckoutStep.Compensating;
        FailureReason = reason.Trim();
        IsExpiredFailure = isExpired;
        CompensationStartedAt = now;
        UpdatedAt = now;
        return Result.Success();
    }

    public Result RecordStockReleased(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Step is CheckoutStep.Rejected or CheckoutStep.Expired)
        {
            return Result.Success();
        }

        if (Step != CheckoutStep.Compensating)
        {
            return CheckoutErrors.CompensationNotStarted;
        }

        if (!StockReleasedAt.HasValue && StockReservedAt.HasValue)
        {
            DateTimeOffset now = timeProvider.GetUtcNow();
            StockReleasedAt = now;
            UpdatedAt = now;
        }

        return Result.Success();
    }

    public Result RecordCouponReverted(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Step is CheckoutStep.Rejected or CheckoutStep.Expired)
        {
            return Result.Success();
        }

        if (Step != CheckoutStep.Compensating)
        {
            return CheckoutErrors.CompensationNotStarted;
        }

        if (!CouponRevertedAt.HasValue && !string.IsNullOrEmpty(CouponCode))
        {
            DateTimeOffset now = timeProvider.GetUtcNow();
            CouponRevertedAt = now;
            UpdatedAt = now;
        }

        return Result.Success();
    }

    public Result RecordPaymentVoided(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Step is CheckoutStep.Rejected or CheckoutStep.Expired)
        {
            return Result.Success();
        }

        if (Step != CheckoutStep.Compensating)
        {
            return CheckoutErrors.CompensationNotStarted;
        }

        if (!PaymentVoidedAt.HasValue && PaymentIntentId.HasValue)
        {
            DateTimeOffset now = timeProvider.GetUtcNow();
            PaymentVoidedAt = now;
            UpdatedAt = now;
        }

        return Result.Success();
    }

    public Result FinalizeCompensation(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Step is CheckoutStep.Rejected or CheckoutStep.Expired)
        {
            return Result.Success();
        }

        if (Step != CheckoutStep.Compensating)
        {
            return CheckoutErrors.CompensationNotStarted;
        }

        if (!CheckoutPolicy.IsCompensationComplete(this))
        {
            return CheckoutErrors.CompensationIncomplete;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Step = IsExpiredFailure ? CheckoutStep.Expired : CheckoutStep.Rejected;
        RejectedAt = now;
        UpdatedAt = now;

        RaiseDomainEvent(new OrderGroupRejectedDomainEvent(
            Id,
            BuyerId,
            IsExpiredFailure,
            FailureReason ?? "Checkout failed.",
            timeProvider));

        return Result.Success();
    }

    public void AnonymizeShippingAddress(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        ShippingAddress = Address.Anonymized(ShippingAddress.CountryCode);
        UpdatedAt = timeProvider.GetUtcNow();
    }
}
