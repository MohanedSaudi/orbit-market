using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Ordering.Domain.Returns.Events;

namespace Orbit.Modules.Ordering.Domain.Returns;

internal sealed class ReturnRequest : AggregateRoot<ReturnRequestId>
{
    public const int MaxDetailsLength = 1000;
    public const int MaxPhotoCount = 5;
    public const int MaxPhotoUrlLength = 500;
    public const int MaxReasonLength = 500;

    private ReturnRequest(
        ReturnRequestId id,
        SubOrderId subOrderId,
        OrderGroupId orderGroupId,
        Guid buyerId,
        Guid storeId,
        ReturnReason reason,
        string? details,
        IReadOnlyList<string> photoUrls,
        Money maxRefundableAmount,
        DateTimeOffset now)
        : base(id)
    {
        SubOrderId = subOrderId;
        OrderGroupId = orderGroupId;
        BuyerId = buyerId;
        StoreId = storeId;
        Status = ReturnStatus.Requested;
        Reason = reason;
        Details = details;
        PhotoUrls = photoUrls;
        Currency = maxRefundableAmount.Currency;
        MaxRefundableAmount = maxRefundableAmount;
        RequestedAt = now;
        UpdatedAt = now;
    }

    private ReturnRequest()
    {
        SubOrderId = null!;
        OrderGroupId = null!;
        PhotoUrls = [];
        Currency = Currency.Egp;
        MaxRefundableAmount = Money.Zero(Currency.Egp);
    }

    public SubOrderId SubOrderId { get; private set; }

    public OrderGroupId OrderGroupId { get; private set; }

    public Guid BuyerId { get; private set; }

    public Guid StoreId { get; private set; }

    public ReturnStatus Status { get; private set; }

    public ReturnReason Reason { get; private set; }

    public string? Details { get; private set; }

    public IReadOnlyList<string> PhotoUrls { get; private set; }

    public Currency Currency { get; private set; }

    public Money MaxRefundableAmount { get; private set; }

    public Money? RefundAmount { get; private set; }

    public DateTimeOffset RequestedAt { get; private set; }

    public DateTimeOffset? ApprovedAt { get; private set; }

    public Guid? ApprovedByUserId { get; private set; }

    public DateTimeOffset? RejectedAt { get; private set; }

    public Guid? RejectedByUserId { get; private set; }

    public string? RejectionReason { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public Guid? CompletedByUserId { get; private set; }

    public string? ResolutionNote { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Result<ReturnRequest> Create(
        SubOrderId subOrderId,
        OrderGroupId orderGroupId,
        Guid buyerId,
        Guid storeId,
        ReturnReason reason,
        string? details,
        IReadOnlyList<string>? photoUrls,
        Money maxRefundableAmount,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(subOrderId);
        ArgumentNullException.ThrowIfNull(orderGroupId);
        ArgumentNullException.ThrowIfNull(maxRefundableAmount);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (buyerId == Guid.Empty)
        {
            return ReturnErrors.InvalidBuyerId;
        }

        if (storeId == Guid.Empty)
        {
            return ReturnErrors.InvalidStoreId;
        }

        if (maxRefundableAmount.MinorUnits <= 0)
        {
            return ReturnErrors.InvalidMaxRefundableAmount;
        }

        string? trimmedDetails = string.IsNullOrWhiteSpace(details) ? null : details.Trim();
        if (trimmedDetails is not null && trimmedDetails.Length > MaxDetailsLength)
        {
            return ReturnErrors.DetailsTooLong;
        }

        Result<List<string>> validatedPhotos = ValidatePhotos(photoUrls);
        if (validatedPhotos.IsFailure)
        {
            return validatedPhotos.Error;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        ReturnRequestId id = ReturnRequestId.New(timeProvider);
        ReturnRequest request = new(
            id,
            subOrderId,
            orderGroupId,
            buyerId,
            storeId,
            reason,
            trimmedDetails,
            validatedPhotos.Value,
            maxRefundableAmount,
            now);

        request.RaiseDomainEvent(new ReturnRequestedDomainEvent(
            request.Id,
            subOrderId,
            orderGroupId,
            buyerId,
            storeId,
            reason,
            trimmedDetails,
            request.PhotoUrls,
            timeProvider));

        return Result.Success(request);
    }

    public Result Approve(Guid actorUserId, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (actorUserId == Guid.Empty)
        {
            return ReturnErrors.InvalidActorId;
        }

        if (Status != ReturnStatus.Requested)
        {
            return ReturnErrors.InvalidTransition(Status, ReturnStatus.Approved);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Status = ReturnStatus.Approved;
        ApprovedAt = now;
        ApprovedByUserId = actorUserId;
        UpdatedAt = now;

        RaiseDomainEvent(new ReturnApprovedDomainEvent(
            Id,
            SubOrderId,
            OrderGroupId,
            BuyerId,
            StoreId,
            actorUserId,
            timeProvider));

        return Result.Success();
    }

    public Result Reject(Guid actorUserId, string rejectionReason, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (actorUserId == Guid.Empty)
        {
            return ReturnErrors.InvalidActorId;
        }

        if (Status != ReturnStatus.Requested)
        {
            return ReturnErrors.InvalidTransition(Status, ReturnStatus.Rejected);
        }

        if (string.IsNullOrWhiteSpace(rejectionReason))
        {
            return ReturnErrors.RejectionReasonRequired;
        }

        string trimmedReason = rejectionReason.Trim();
        if (trimmedReason.Length > MaxReasonLength)
        {
            return ReturnErrors.RejectionReasonTooLong;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Status = ReturnStatus.Rejected;
        RejectedAt = now;
        RejectedByUserId = actorUserId;
        RejectionReason = trimmedReason;
        UpdatedAt = now;

        RaiseDomainEvent(new ReturnRejectedDomainEvent(
            Id,
            SubOrderId,
            OrderGroupId,
            BuyerId,
            StoreId,
            actorUserId,
            trimmedReason,
            timeProvider));

        return Result.Success();
    }

    public Result Complete(
        Guid actorUserId,
        Money refundAmount,
        string? resolutionNote,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(refundAmount);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (actorUserId == Guid.Empty)
        {
            return ReturnErrors.InvalidActorId;
        }

        if (Status == ReturnStatus.Completed)
        {
            return ReturnErrors.AlreadyCompleted;
        }

        if (Status != ReturnStatus.Approved)
        {
            return ReturnErrors.InvalidTransition(Status, ReturnStatus.Completed);
        }

        if (refundAmount.Currency != Currency)
        {
            return ReturnErrors.CurrencyMismatch;
        }

        if (refundAmount.MinorUnits <= 0)
        {
            return ReturnErrors.InvalidRefundAmount;
        }

        if (refundAmount.MinorUnits > MaxRefundableAmount.MinorUnits)
        {
            return ReturnErrors.RefundExceedsOrderTotal;
        }

        string? trimmedNote = string.IsNullOrWhiteSpace(resolutionNote) ? null : resolutionNote.Trim();
        if (trimmedNote is not null && trimmedNote.Length > MaxReasonLength)
        {
            return ReturnErrors.ResolutionNoteTooLong;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Status = ReturnStatus.Completed;
        RefundAmount = refundAmount;
        CompletedAt = now;
        CompletedByUserId = actorUserId;
        ResolutionNote = trimmedNote;
        UpdatedAt = now;

        RaiseDomainEvent(new ReturnCompletedDomainEvent(
            Id,
            SubOrderId,
            OrderGroupId,
            BuyerId,
            StoreId,
            Reason,
            refundAmount,
            trimmedNote,
            timeProvider));

        return Result.Success();
    }

    private static Result<List<string>> ValidatePhotos(IReadOnlyList<string>? photoUrls)
    {
        if (photoUrls is null || photoUrls.Count == 0)
        {
            return Result.Success(new List<string>());
        }

        if (photoUrls.Count > MaxPhotoCount)
        {
            return ReturnErrors.TooManyPhotos;
        }

        List<string> normalized = new(photoUrls.Count);
        foreach (string? rawUrl in photoUrls)
        {
            if (string.IsNullOrWhiteSpace(rawUrl))
            {
                return ReturnErrors.InvalidPhotoUrl;
            }

            string trimmed = rawUrl.Trim();
            if (trimmed.Length > MaxPhotoUrlLength || !IsAllowedPhotoUrl(trimmed))
            {
                return ReturnErrors.InvalidPhotoUrl;
            }

            normalized.Add(trimmed);
        }

        return Result.Success(normalized);
    }

    private static bool IsAllowedPhotoUrl(string url)
    {
        if (url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal))
        {
            return true;
        }

        return Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
    }
}
