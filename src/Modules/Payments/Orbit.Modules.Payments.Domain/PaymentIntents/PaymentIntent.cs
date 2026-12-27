using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.PaymentIntents.Events;

namespace Orbit.Modules.Payments.Domain.PaymentIntents;

internal sealed class PaymentIntent : AggregateRoot<PaymentIntentId>
{
    public const int MaxIdempotencyKeyLength = 128;
    public const int MaxReasonLength = 500;

    private PaymentIntent(
        PaymentIntentId id,
        Guid orderGroupId,
        Guid buyerId,
        Money amount,
        PaymentMethod paymentMethod,
        CaptureMode captureMode,
        string idempotencyKey,
        DateTimeOffset createdAt,
        PaymentPurpose purpose,
        Guid? storeId)
        : base(id)
    {
        OrderGroupId = orderGroupId;
        BuyerId = buyerId;
        Purpose = purpose;
        StoreId = storeId;
        Amount = amount;
        AuthorizedAmount = Money.Zero(amount.Currency);
        CapturedAmount = Money.Zero(amount.Currency);
        RefundedAmount = Money.Zero(amount.Currency);
        PaymentMethod = paymentMethod;
        CaptureMode = captureMode;
        IdempotencyKey = idempotencyKey;
        Status = PaymentStatus.Pending;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    private PaymentIntent()
    {
        IdempotencyKey = string.Empty;
        Amount = Money.Zero(Currency.Egp);
        AuthorizedAmount = Money.Zero(Currency.Egp);
        CapturedAmount = Money.Zero(Currency.Egp);
        RefundedAmount = Money.Zero(Currency.Egp);
    }

    public Guid OrderGroupId { get; private set; }

    public Guid BuyerId { get; private set; }

    public PaymentPurpose Purpose { get; private set; } = PaymentPurpose.OrderCheckout;

    public Guid? StoreId { get; private set; }

    public string IdempotencyKey { get; private set; }

    public Money Amount { get; private set; }

    public Money AuthorizedAmount { get; private set; }

    public Money CapturedAmount { get; private set; }

    public Money RefundedAmount { get; private set; }

    public PaymentStatus Status { get; private set; }

    public CaptureMode CaptureMode { get; private set; }

    public PaymentMethod PaymentMethod { get; private set; }

    public ProviderReference? ProviderReference { get; private set; }

    public string? FailureReason { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? AuthorizedAt { get; private set; }

    public DateTimeOffset? CapturedAt { get; private set; }

    public DateTimeOffset? VoidedAt { get; private set; }

    public DateTimeOffset? FailedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public Money RemainingCapturableAmount
    {
        get
        {
            long ceiling = Status == PaymentStatus.Pending && CaptureMode == CaptureMode.CaptureAtCheckout
                ? Amount.MinorUnits
                : AuthorizedAmount.MinorUnits;
            long remaining = Math.Max(0, ceiling - CapturedAmount.MinorUnits);
            return Money.FromMinorUnits(remaining, Amount.Currency).Value;
        }
    }

    public Money RemainingRefundableAmount
    {
        get
        {
            long remaining = Math.Max(0, CapturedAmount.MinorUnits - RefundedAmount.MinorUnits);
            return Money.FromMinorUnits(remaining, Amount.Currency).Value;
        }
    }

    public static Result<PaymentIntent> Create(
        Guid orderGroupId,
        Guid buyerId,
        Money amount,
        PaymentMethod paymentMethod,
        CaptureMode captureMode,
        string idempotencyKey,
        TimeProvider timeProvider,
        PaymentPurpose purpose = PaymentPurpose.OrderCheckout,
        Guid? storeId = null)
    {
        ArgumentNullException.ThrowIfNull(amount);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (orderGroupId == Guid.Empty)
        {
            return PaymentErrors.InvalidOrderGroupId;
        }

        if (buyerId == Guid.Empty)
        {
            return PaymentErrors.InvalidBuyerId;
        }

        if (!Enum.IsDefined(purpose))
        {
            return PaymentErrors.UnsupportedPaymentPurpose;
        }

        Guid? normalizedStoreId = null;
        if (purpose == PaymentPurpose.AdTopUp)
        {
            if (!storeId.HasValue || storeId.Value == Guid.Empty)
            {
                return PaymentErrors.InvalidStoreId;
            }

            normalizedStoreId = storeId.Value;
        }

        if (amount.MinorUnits <= 0)
        {
            return PaymentErrors.InvalidAmount;
        }

        string normalizedKey = idempotencyKey?.Trim() ?? string.Empty;
        if (normalizedKey.Length == 0 || normalizedKey.Length > MaxIdempotencyKeyLength)
        {
            return PaymentErrors.InvalidIdempotencyKey;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        PaymentIntent intent = new(
            PaymentIntentId.New(timeProvider),
            orderGroupId,
            buyerId,
            amount,
            paymentMethod,
            captureMode,
            normalizedKey,
            now,
            purpose,
            normalizedStoreId);

        return Result.Success(intent);
    }

    public Result Authorize(ProviderReference providerReference, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(providerReference);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status != PaymentStatus.Pending)
        {
            return PaymentErrors.InvalidStatusTransition(Status, PaymentStatus.Authorized);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        AuthorizedAmount = Amount;
        ProviderReference = providerReference;
        Status = PaymentStatus.Authorized;
        AuthorizedAt = now;
        UpdatedAt = now;

        RaiseDomainEvent(new PaymentAuthorizedDomainEvent(
            Id,
            OrderGroupId,
            BuyerId,
            AuthorizedAmount,
            providerReference,
            timeProvider));

        return Result.Success();
    }

    public Result Capture(Money amount, ProviderReference providerReference, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(amount);
        ArgumentNullException.ThrowIfNull(providerReference);
        ArgumentNullException.ThrowIfNull(timeProvider);

        Result amountCheck = ValidateAmountAndCurrency(amount);
        if (amountCheck.IsFailure)
        {
            return amountCheck;
        }

        if (Status == PaymentStatus.Pending)
        {
            if (CaptureMode != CaptureMode.CaptureAtCheckout)
            {
                return PaymentErrors.InvalidStatusTransition(Status, PaymentStatus.Captured);
            }

            if (amount.MinorUnits > Amount.MinorUnits)
            {
                return PaymentErrors.CaptureExceedsAuthorized;
            }

            AuthorizedAmount = Amount;
            AuthorizedAt ??= timeProvider.GetUtcNow();
        }
        else if (Status is PaymentStatus.Authorized or PaymentStatus.PartiallyCaptured
            || (Status is PaymentStatus.PartiallyRefunded or PaymentStatus.Refunded
                && CaptureMode == CaptureMode.AuthThenCapture
                && AuthorizedAmount.MinorUnits > CapturedAmount.MinorUnits))
        {
            long remaining = AuthorizedAmount.MinorUnits - CapturedAmount.MinorUnits;
            if (amount.MinorUnits > remaining)
            {
                return PaymentErrors.CaptureExceedsAuthorized;
            }
        }
        else
        {
            return PaymentErrors.InvalidStatusTransition(Status, PaymentStatus.Captured);
        }

        Result<Money> nextCaptured = CapturedAmount.Add(amount);
        if (nextCaptured.IsFailure)
        {
            return nextCaptured.Error;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        CapturedAmount = nextCaptured.Value;
        ProviderReference = providerReference;
        Status = CapturedAmount.MinorUnits == AuthorizedAmount.MinorUnits
            ? (RefundedAmount.MinorUnits > 0 ? PaymentStatus.PartiallyRefunded : PaymentStatus.Captured)
            : PaymentStatus.PartiallyCaptured;
        CapturedAt ??= now;
        UpdatedAt = now;

        if (Purpose == PaymentPurpose.AdTopUp)
        {
            if (Status == PaymentStatus.Captured && StoreId.HasValue)
            {
                RaiseDomainEvent(new AdTopUpPaymentCapturedDomainEvent(
                    Id,
                    OrderGroupId,
                    StoreId.Value,
                    CapturedAmount,
                    providerReference,
                    timeProvider));
            }
        }
        else
        {
            RaiseDomainEvent(new PaymentCapturedDomainEvent(
                Id,
                OrderGroupId,
                BuyerId,
                amount,
                CapturedAmount,
                providerReference,
                timeProvider));
        }

        return Result.Success();
    }

    public Result Void(string reason, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        string normalizedReason = reason?.Trim() ?? string.Empty;
        if (normalizedReason.Length == 0 || normalizedReason.Length > MaxReasonLength)
        {
            return PaymentErrors.VoidReasonRequired;
        }

        if (CapturedAmount.MinorUnits > 0)
        {
            return PaymentErrors.VoidAfterCapture;
        }

        if (Status is not (PaymentStatus.Pending or PaymentStatus.Authorized))
        {
            return PaymentErrors.InvalidStatusTransition(Status, PaymentStatus.Voided);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Status = PaymentStatus.Voided;
        VoidedAt = now;
        UpdatedAt = now;

        RaiseDomainEvent(new PaymentVoidedDomainEvent(
            Id,
            OrderGroupId,
            BuyerId,
            normalizedReason,
            timeProvider));

        return Result.Success();
    }

    public Result Refund(
        Money amount,
        string reason,
        ProviderReference? refundReference,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(amount);
        ArgumentNullException.ThrowIfNull(timeProvider);

        Result amountCheck = ValidateAmountAndCurrency(amount);
        if (amountCheck.IsFailure)
        {
            return amountCheck;
        }

        string normalizedReason = reason?.Trim() ?? string.Empty;
        if (normalizedReason.Length == 0 || normalizedReason.Length > MaxReasonLength)
        {
            return PaymentErrors.RefundReasonRequired;
        }

        if (Status is PaymentStatus.Pending or PaymentStatus.Voided or PaymentStatus.Failed)
        {
            return PaymentErrors.InvalidStatusTransition(Status, PaymentStatus.Refunded);
        }

        long remainingRefundable = CapturedAmount.MinorUnits - RefundedAmount.MinorUnits;
        if (amount.MinorUnits > remainingRefundable)
        {
            return PaymentErrors.RefundExceedsCapture;
        }

        Result<Money> nextRefunded = RefundedAmount.Add(amount);
        if (nextRefunded.IsFailure)
        {
            return nextRefunded.Error;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        RefundedAmount = nextRefunded.Value;
        Status = RefundedAmount.MinorUnits == CapturedAmount.MinorUnits
            ? PaymentStatus.Refunded
            : PaymentStatus.PartiallyRefunded;
        UpdatedAt = now;

        RaiseDomainEvent(new RefundIssuedDomainEvent(
            Id,
            OrderGroupId,
            BuyerId,
            amount,
            RefundedAmount,
            normalizedReason,
            refundReference,
            timeProvider));

        return Result.Success();
    }

    public Result Fail(string reason, ProviderReference? providerReference, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        string normalizedReason = reason?.Trim() ?? string.Empty;
        if (normalizedReason.Length == 0 || normalizedReason.Length > MaxReasonLength)
        {
            return PaymentErrors.FailureReasonRequired;
        }

        if (Status != PaymentStatus.Pending)
        {
            return PaymentErrors.InvalidStatusTransition(Status, PaymentStatus.Failed);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Status = PaymentStatus.Failed;
        FailureReason = normalizedReason;
        if (providerReference is not null)
        {
            ProviderReference = providerReference;
        }

        FailedAt = now;
        UpdatedAt = now;

        RaiseDomainEvent(new PaymentFailedDomainEvent(
            Id,
            OrderGroupId,
            BuyerId,
            normalizedReason,
            providerReference,
            timeProvider));

        return Result.Success();
    }

    private Result ValidateAmountAndCurrency(Money amount)
    {
        if (amount.MinorUnits <= 0)
        {
            return PaymentErrors.InvalidAmount;
        }

        if (amount.Currency != Amount.Currency)
        {
            return PaymentErrors.CurrencyMismatch;
        }

        return Result.Success();
    }
}
