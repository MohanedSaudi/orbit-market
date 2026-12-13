using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Orders.Events;

namespace Orbit.Modules.Ordering.Domain.Orders;

internal sealed class SubOrder : AggregateRoot<SubOrderId>
{
    public const int DefaultReturnWindowDays = 14;
    public const int MaxReviewFlagReasonLength = 500;
    public const string VendorSuspendedFlagPrefix = "VendorSuspended:";
    public const string ChargebackOpenedFlagPrefix = "ChargebackOpened:";

    private readonly List<OrderLine> _lines = [];

    private SubOrder(
        SubOrderId id,
        OrderGroupId orderGroupId,
        Guid buyerId,
        Guid storeId,
        Address shippingAddress,
        Money shippingFee,
        Money subtotal,
        Money total,
        int returnWindowDays,
        DateTimeOffset now,
        List<OrderLine> lines)
        : base(id)
    {
        OrderGroupId = orderGroupId;
        BuyerId = buyerId;
        StoreId = storeId;
        Status = SubOrderStatus.Placed;
        ShippingAddress = shippingAddress;
        ShippingFee = shippingFee;
        Subtotal = subtotal;
        Total = total;
        Currency = total.Currency;
        ReturnWindowDays = returnWindowDays;
        PlacedAt = now;
        UpdatedAt = now;
        _lines = lines;
    }

    private SubOrder()
    {
        OrderGroupId = null!;
        ShippingAddress = null!;
        ShippingFee = Money.Zero(Currency.Egp);
        Subtotal = Money.Zero(Currency.Egp);
        Total = Money.Zero(Currency.Egp);
        Currency = Currency.Egp;
    }

    public OrderGroupId OrderGroupId { get; private set; }

    public Guid BuyerId { get; private set; }

    public Guid StoreId { get; private set; }

    public SubOrderStatus Status { get; private set; }

    public Address ShippingAddress { get; private set; }

    public Money ShippingFee { get; private set; }

    public Money Subtotal { get; private set; }

    public Money Total { get; private set; }

    public Currency Currency { get; private set; }

    public int ReturnWindowDays { get; private set; }

    public DateTimeOffset PlacedAt { get; private set; }

    public DateTimeOffset? ConfirmedAt { get; private set; }

    public DateTimeOffset? PackedAt { get; private set; }

    public DateTimeOffset? ShippedAt { get; private set; }

    public DateTimeOffset? DeliveredAt { get; private set; }

    public DateTimeOffset? ReturnWindowClosesAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    public string? CancellationReason { get; private set; }

    public Guid? ShipmentId { get; private set; }

    public bool IsFlaggedForReview { get; private set; }

    public string? ReviewFlagReason { get; private set; }

    public DateTimeOffset? ReviewFlaggedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyList<OrderLine> Lines => _lines.AsReadOnly();

    public static Result<SubOrder> Place(
        OrderGroupId orderGroupId,
        Guid buyerId,
        Guid storeId,
        Address shippingAddress,
        Money shippingFee,
        IReadOnlyList<OrderLineInput> lineInputs,
        TimeProvider timeProvider,
        int returnWindowDays = DefaultReturnWindowDays)
    {
        ArgumentNullException.ThrowIfNull(orderGroupId);
        ArgumentNullException.ThrowIfNull(shippingAddress);
        ArgumentNullException.ThrowIfNull(shippingFee);
        ArgumentNullException.ThrowIfNull(lineInputs);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (buyerId == Guid.Empty)
        {
            return SubOrderErrors.InvalidBuyerId;
        }

        if (storeId == Guid.Empty)
        {
            return SubOrderErrors.InvalidStoreId;
        }

        if (returnWindowDays <= 0)
        {
            return SubOrderErrors.InvalidReturnWindow;
        }

        if (lineInputs.Count == 0)
        {
            return SubOrderErrors.EmptyLines;
        }

        Currency currency = shippingFee.Currency;
        SubOrderId subOrderId = SubOrderId.New(timeProvider);
        List<OrderLine> lines = new(lineInputs.Count);
        Money subtotal = Money.Zero(currency);

        foreach (OrderLineInput input in lineInputs)
        {
            ArgumentNullException.ThrowIfNull(input);

            if (input.StoreId != storeId)
            {
                return SubOrderErrors.VendorMismatch;
            }

            if (input.SkuId == Guid.Empty)
            {
                return SubOrderErrors.InvalidSkuId;
            }

            if (string.IsNullOrWhiteSpace(input.SkuCode))
            {
                return SubOrderErrors.InvalidSkuCode;
            }

            if (input.PriceSnapshot.Currency != currency)
            {
                return SubOrderErrors.CurrencyMismatch;
            }

            Result<Money> expectedGross = input.PriceSnapshot.UnitPrice.Multiply(input.Quantity);
            if (expectedGross.IsFailure || expectedGross.Value != input.PriceSnapshot.GrossAmount)
            {
                return SubOrderErrors.LineGrossMismatch;
            }

            Result<Money> nextSubtotal = subtotal.Add(input.PriceSnapshot.NetAmount);
            if (nextSubtotal.IsFailure)
            {
                return nextSubtotal.Error;
            }

            subtotal = nextSubtotal.Value;
            lines.Add(OrderLine.Create(
                subOrderId,
                input.SkuId,
                input.SkuCode.Trim(),
                input.Quantity,
                input.PriceSnapshot,
                timeProvider));
        }

        Result<Money> totalResult = subtotal.Add(shippingFee);
        if (totalResult.IsFailure)
        {
            return totalResult.Error;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        SubOrder subOrder = new(
            subOrderId,
            orderGroupId,
            buyerId,
            storeId,
            shippingAddress,
            shippingFee,
            subtotal,
            totalResult.Value,
            returnWindowDays,
            now,
            lines);

        subOrder.RaiseDomainEvent(new OrderPlacedDomainEvent(
            subOrder.Id,
            orderGroupId,
            buyerId,
            storeId,
            subOrder.Total,
            timeProvider));

        return Result.Success(subOrder);
    }

    public Result Confirm(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (IsFlaggedForReview)
        {
            return SubOrderErrors.FlaggedForReview;
        }

        if (Status != SubOrderStatus.Placed)
        {
            return SubOrderErrors.InvalidTransition(Status, SubOrderStatus.Confirmed);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Status = SubOrderStatus.Confirmed;
        ConfirmedAt = now;
        UpdatedAt = now;
        RaiseDomainEvent(new OrderConfirmedDomainEvent(Id, OrderGroupId, BuyerId, StoreId, timeProvider));
        return Result.Success();
    }

    public Result Pack(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (IsFlaggedForReview)
        {
            return SubOrderErrors.FlaggedForReview;
        }

        if (Status != SubOrderStatus.Confirmed)
        {
            return SubOrderErrors.InvalidTransition(Status, SubOrderStatus.Packed);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Status = SubOrderStatus.Packed;
        PackedAt = now;
        UpdatedAt = now;
        RaiseDomainEvent(new OrderPackedDomainEvent(Id, OrderGroupId, BuyerId, StoreId, timeProvider));
        return Result.Success();
    }

    public Result MarkShipped(Guid shipmentId, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status != SubOrderStatus.Packed)
        {
            return SubOrderErrors.InvalidTransition(Status, SubOrderStatus.Shipped);
        }

        if (shipmentId == Guid.Empty)
        {
            return SubOrderErrors.InvalidShipmentId;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Status = SubOrderStatus.Shipped;
        ShipmentId = shipmentId;
        ShippedAt = now;
        UpdatedAt = now;
        RaiseDomainEvent(new OrderShippedDomainEvent(Id, OrderGroupId, BuyerId, StoreId, shipmentId, timeProvider));
        return Result.Success();
    }

    public Result MarkDelivered(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status != SubOrderStatus.Shipped)
        {
            return SubOrderErrors.InvalidTransition(Status, SubOrderStatus.Delivered);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        DateTimeOffset returnDeadline = now.AddDays(ReturnWindowDays);
        Status = SubOrderStatus.Delivered;
        DeliveredAt = now;
        ReturnWindowClosesAt = returnDeadline;
        UpdatedAt = now;
        RaiseDomainEvent(new OrderDeliveredDomainEvent(Id, OrderGroupId, BuyerId, StoreId, returnDeadline, timeProvider));
        return Result.Success();
    }

    public Result CloseReturnWindow(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status != SubOrderStatus.Delivered)
        {
            return SubOrderErrors.InvalidTransition(Status, SubOrderStatus.Completed);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        if (ReturnWindowClosesAt is null || now < ReturnWindowClosesAt.Value)
        {
            return SubOrderErrors.ReturnWindowStillOpen;
        }

        Status = SubOrderStatus.Completed;
        CompletedAt = now;
        UpdatedAt = now;
        RaiseDomainEvent(new ReturnWindowClosedDomainEvent(Id, OrderGroupId, StoreId, Total, timeProvider));
        RaiseDomainEvent(new OrderCompletedDomainEvent(Id, OrderGroupId, BuyerId, StoreId, Total, timeProvider));
        return Result.Success();
    }

    public Result Cancel(string reason, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status == SubOrderStatus.Cancelled)
        {
            return SubOrderErrors.AlreadyCancelled;
        }

        if (!IsCancellableState(Status))
        {
            return SubOrderErrors.CannotCancelAfterShipment;
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return SubOrderErrors.CancellationReasonRequired;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        string trimmedReason = reason.Trim();
        Money refundableAmount = Total;

        foreach (OrderLine line in _lines)
        {
            if (!line.IsCancelled)
            {
                line.Cancel(trimmedReason, now);
            }
        }

        Status = SubOrderStatus.Cancelled;
        CancelledAt = now;
        CancellationReason = trimmedReason;
        UpdatedAt = now;
        RaiseDomainEvent(new OrderCancelledDomainEvent(
            Id,
            OrderGroupId,
            BuyerId,
            StoreId,
            refundableAmount,
            trimmedReason,
            timeProvider));
        return Result.Success();
    }

    public Result CancelLine(OrderLineId lineId, string reason, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(lineId);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status == SubOrderStatus.Cancelled)
        {
            return SubOrderErrors.AlreadyCancelled;
        }

        if (!IsCancellableState(Status))
        {
            return SubOrderErrors.CannotCancelAfterShipment;
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return SubOrderErrors.CancellationReasonRequired;
        }

        OrderLine? line = _lines.Find(item => item.Id == lineId);
        if (line is null)
        {
            return SubOrderErrors.LineNotFound;
        }

        if (line.IsCancelled)
        {
            return SubOrderErrors.LineAlreadyCancelled;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        string trimmedReason = reason.Trim();
        line.Cancel(trimmedReason, now);

        RaiseDomainEvent(new LineCancelledDomainEvent(
            Id,
            OrderGroupId,
            line.Id,
            StoreId,
            line.SkuId,
            line.Quantity.Value,
            line.LineTotal,
            trimmedReason,
            timeProvider));

        RecalculateTotals();
        UpdatedAt = now;

        if (_lines.All(item => item.IsCancelled))
        {
            Money refundableRemaining = ShippingFee;
            Subtotal = Money.Zero(Currency);
            Total = Money.Zero(Currency);
            Status = SubOrderStatus.Cancelled;
            CancelledAt = now;
            CancellationReason = trimmedReason;
            RaiseDomainEvent(new OrderCancelledDomainEvent(
                Id,
                OrderGroupId,
                BuyerId,
                StoreId,
                refundableRemaining,
                trimmedReason,
                timeProvider));
        }

        return Result.Success();
    }

    public Result RequestReturn(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status != SubOrderStatus.Delivered)
        {
            return SubOrderErrors.InvalidTransition(Status, SubOrderStatus.ReturnRequested);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        if (ReturnWindowClosesAt is null || now > ReturnWindowClosesAt.Value)
        {
            return SubOrderErrors.ReturnWindowClosed;
        }

        Status = SubOrderStatus.ReturnRequested;
        UpdatedAt = now;
        return Result.Success();
    }

    public Result RejectReturn(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status != SubOrderStatus.ReturnRequested)
        {
            return SubOrderErrors.InvalidTransition(Status, SubOrderStatus.Delivered);
        }

        Status = SubOrderStatus.Delivered;
        UpdatedAt = timeProvider.GetUtcNow();
        return Result.Success();
    }

    public Result MarkReturned(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status != SubOrderStatus.ReturnRequested)
        {
            return SubOrderErrors.InvalidTransition(Status, SubOrderStatus.Returned);
        }

        Status = SubOrderStatus.Returned;
        UpdatedAt = timeProvider.GetUtcNow();
        return Result.Success();
    }

    public Result MarkReturnedToSender(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status != SubOrderStatus.Shipped)
        {
            return SubOrderErrors.InvalidTransition(Status, SubOrderStatus.ReturnedToSender);
        }

        Status = SubOrderStatus.ReturnedToSender;
        UpdatedAt = timeProvider.GetUtcNow();
        return Result.Success();
    }

    public Result MarkRefunded(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status != SubOrderStatus.ReturnedToSender)
        {
            return SubOrderErrors.InvalidTransition(Status, SubOrderStatus.Refunded);
        }

        Status = SubOrderStatus.Refunded;
        UpdatedAt = timeProvider.GetUtcNow();
        return Result.Success();
    }

    public void AnonymizeShippingAddress(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        ShippingAddress = Address.Anonymized(ShippingAddress.CountryCode);
        UpdatedAt = timeProvider.GetUtcNow();
    }

    public bool IsUnshippedOpenOrder() => IsCancellableState(Status);

    public bool FlagForReview(string reason, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (!IsUnshippedOpenOrder())
        {
            return false;
        }

        string trimmed = string.IsNullOrWhiteSpace(reason) ? "Flagged for review." : reason.Trim();
        if (trimmed.Length > MaxReviewFlagReasonLength)
        {
            trimmed = trimmed[..MaxReviewFlagReasonLength];
        }

        if (IsFlaggedForReview && string.Equals(ReviewFlagReason, trimmed, StringComparison.Ordinal))
        {
            return false;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        IsFlaggedForReview = true;
        ReviewFlagReason = trimmed;
        ReviewFlaggedAt = now;
        UpdatedAt = now;
        return true;
    }

    public bool FlagForChargeback(string reason, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        string trimmed = string.IsNullOrWhiteSpace(reason)
            ? $"{ChargebackOpenedFlagPrefix} Chargeback opened."
            : reason.Trim();
        if (!trimmed.StartsWith(ChargebackOpenedFlagPrefix, StringComparison.Ordinal))
        {
            trimmed = $"{ChargebackOpenedFlagPrefix} {trimmed}";
        }

        if (trimmed.Length > MaxReviewFlagReasonLength)
        {
            trimmed = trimmed[..MaxReviewFlagReasonLength];
        }

        if (IsFlaggedForReview && string.Equals(ReviewFlagReason, trimmed, StringComparison.Ordinal))
        {
            return false;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        IsFlaggedForReview = true;
        ReviewFlagReason = trimmed;
        ReviewFlaggedAt = now;
        UpdatedAt = now;
        return true;
    }

    public bool ClearVendorSuspensionReviewFlag(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (!IsFlaggedForReview
            || ReviewFlagReason is null
            || !ReviewFlagReason.StartsWith(VendorSuspendedFlagPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        IsFlaggedForReview = false;
        ReviewFlagReason = null;
        ReviewFlaggedAt = null;
        UpdatedAt = timeProvider.GetUtcNow();
        return true;
    }

    private static bool IsCancellableState(SubOrderStatus status) =>
        status is SubOrderStatus.Placed or SubOrderStatus.Confirmed or SubOrderStatus.Packed;

    private void RecalculateTotals()
    {
        Money activeSubtotal = Money.Zero(Currency);
        foreach (OrderLine line in _lines)
        {
            if (!line.IsCancelled)
            {
                activeSubtotal = activeSubtotal.Add(line.PriceSnapshot.NetAmount).Value;
            }
        }

        Subtotal = activeSubtotal;
        Total = activeSubtotal.Add(ShippingFee).Value;
    }
}
