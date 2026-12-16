using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Reviews;

internal sealed record ReviewId(Guid Value) : StronglyTypedId(Value)
{
    public static ReviewId Create(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static ReviewId From(Guid value) => new(value);
}

internal static class ReviewErrors
{
    public static readonly Error DuplicateOrderLineReview = Error.Conflict(
        "Reviews.DuplicateOrderLineReview",
        "A review has already been submitted for this order line.");

    public static readonly Error NotFound = Error.NotFound(
        "Reviews.NotFound",
        "The requested review was not found.");

    public static readonly Error VerifiedPurchaseRequired = Error.Validation(
        "Reviews.VerifiedPurchaseRequired",
        "Reviews can only be submitted for delivered order lines.");

    public static readonly Error Forbidden = Error.Forbidden(
        "Reviews.Forbidden",
        "You do not have permission to access or modify this review.");

    public static readonly Error NotPending = Error.Conflict(
        "Reviews.NotPending",
        "Only pending reviews can be moderated.");

    public static readonly Error AlreadyDeleted = Error.Conflict(
        "Reviews.AlreadyDeleted",
        "The review has already been deleted.");
}

internal sealed record ReviewSubmittedDomainEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ReviewId,
    Guid ProductId,
    Guid StoreId,
    Guid BuyerId,
    int Rating) : IDomainEvent;

internal sealed record ReviewPublishedDomainEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ReviewId,
    Guid ProductId,
    Guid StoreId,
    int Rating) : IDomainEvent;

internal sealed record ReviewRejectedDomainEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ReviewId,
    Guid ProductId,
    Guid BuyerId,
    string Reason) : IDomainEvent;

internal sealed class Review : AggregateRoot<ReviewId>
{
    public const int MinRating = 1;
    public const int MaxRating = 5;
    public const int MaxAuthorNameLength = 80;
    public const int MaxTitleLength = 120;
    public const int MaxBodyLength = 2000;
    public const int MaxModerationReasonLength = 500;
    public const string DefaultAuthorDisplayName = "Verified Buyer";
    public const string AnonymizedAuthorDisplayName = "Deleted User";

    private Review(
        ReviewId id,
        Guid orderLineId,
        Guid subOrderId,
        Guid productId,
        Guid variantId,
        Guid storeId,
        Guid buyerId,
        string authorDisplayName,
        int rating,
        string title,
        string body,
        DateTimeOffset nowUtc)
        : base(id)
    {
        OrderLineId = orderLineId;
        SubOrderId = subOrderId;
        ProductId = productId;
        VariantId = variantId;
        StoreId = storeId;
        BuyerId = buyerId;
        AuthorDisplayName = authorDisplayName;
        IsAnonymized = false;
        Rating = rating;
        Title = title;
        Body = body;
        Status = ReviewStatus.Pending;
        CreatedAtUtc = nowUtc;
        UpdatedAtUtc = nowUtc;
    }

    private Review()
    {
    }

    public Guid OrderLineId { get; private set; }

    public Guid SubOrderId { get; private set; }

    public Guid ProductId { get; private set; }

    public Guid VariantId { get; private set; }

    public Guid StoreId { get; private set; }

    public Guid? BuyerId { get; private set; }

    public string AuthorDisplayName { get; private set; } = string.Empty;

    public bool IsAnonymized { get; private set; }

    public int Rating { get; private set; }

    public string Title { get; private set; } = string.Empty;

    public string Body { get; private set; } = string.Empty;

    public ReviewStatus Status { get; private set; }

    public string? ModerationReason { get; private set; }

    public Guid? ModeratedByUserId { get; private set; }

    public DateTimeOffset? ModeratedAtUtc { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public DateTimeOffset? DeletedAtUtc { get; private set; }

    public static Result<Review> Create(
        Guid orderLineId,
        Guid subOrderId,
        Guid productId,
        Guid variantId,
        Guid storeId,
        Guid buyerId,
        string? authorDisplayName,
        int rating,
        string? title,
        string body,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (orderLineId == Guid.Empty ||
            subOrderId == Guid.Empty ||
            productId == Guid.Empty ||
            variantId == Guid.Empty ||
            storeId == Guid.Empty ||
            buyerId == Guid.Empty)
        {
            return Error.Validation("Reviews.InvalidReference", "Order line, product, store, and buyer identifiers are required.");
        }

        if (rating is < MinRating or > MaxRating)
        {
            return Error.Validation("Reviews.InvalidRating", $"Rating must be between {MinRating} and {MaxRating}.");
        }

        string trimmedBody = body?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedBody) || trimmedBody.Length > MaxBodyLength)
        {
            return Error.Validation("Reviews.InvalidBody", $"Review body must be between 1 and {MaxBodyLength} characters.");
        }

        string trimmedTitle = title?.Trim() ?? string.Empty;
        if (trimmedTitle.Length > MaxTitleLength)
        {
            return Error.Validation("Reviews.InvalidTitle", $"Review title cannot exceed {MaxTitleLength} characters.");
        }

        string normalizedAuthor = string.IsNullOrWhiteSpace(authorDisplayName)
            ? DefaultAuthorDisplayName
            : authorDisplayName.Trim();
        if (normalizedAuthor.Length > MaxAuthorNameLength)
        {
            normalizedAuthor = normalizedAuthor[..MaxAuthorNameLength];
        }

        DateTimeOffset nowUtc = timeProvider.GetUtcNow();
        ReviewId reviewId = ReviewId.Create(timeProvider);
        Review review = new(
            reviewId,
            orderLineId,
            subOrderId,
            productId,
            variantId,
            storeId,
            buyerId,
            normalizedAuthor,
            rating,
            trimmedTitle,
            trimmedBody,
            nowUtc);

        review.RaiseDomainEvent(new ReviewSubmittedDomainEvent(
            StronglyTypedId.NewGuid(timeProvider),
            nowUtc,
            reviewId.Value,
            productId,
            storeId,
            buyerId,
            rating));

        return Result.Success(review);
    }

    public Result Approve(Guid moderatorUserId, DateTimeOffset nowUtc)
    {
        if (moderatorUserId == Guid.Empty)
        {
            return Error.Validation("Reviews.InvalidModerator", "Moderator user id is required.");
        }

        if (Status != ReviewStatus.Pending)
        {
            return ReviewErrors.NotPending;
        }

        DateTimeOffset utcNow = nowUtc.ToUniversalTime();
        Status = ReviewStatus.Approved;
        ModerationReason = null;
        ModeratedByUserId = moderatorUserId;
        ModeratedAtUtc = utcNow;
        UpdatedAtUtc = utcNow;

        RaiseDomainEvent(new ReviewPublishedDomainEvent(
            Guid.CreateVersion7(utcNow),
            utcNow,
            Id.Value,
            ProductId,
            StoreId,
            Rating));

        return Result.Success();
    }

    public Result Reject(Guid moderatorUserId, string reason, DateTimeOffset nowUtc)
    {
        if (moderatorUserId == Guid.Empty)
        {
            return Error.Validation("Reviews.InvalidModerator", "Moderator user id is required.");
        }

        string trimmedReason = reason?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedReason) || trimmedReason.Length > MaxModerationReasonLength)
        {
            return Error.Validation(
                "Reviews.InvalidModerationReason",
                $"Moderation rejection reason must be between 1 and {MaxModerationReasonLength} characters.");
        }

        if (Status != ReviewStatus.Pending)
        {
            return ReviewErrors.NotPending;
        }

        DateTimeOffset utcNow = nowUtc.ToUniversalTime();
        Status = ReviewStatus.Rejected;
        ModerationReason = trimmedReason;
        ModeratedByUserId = moderatorUserId;
        ModeratedAtUtc = utcNow;
        UpdatedAtUtc = utcNow;

        RaiseDomainEvent(new ReviewRejectedDomainEvent(
            Guid.CreateVersion7(utcNow),
            utcNow,
            Id.Value,
            ProductId,
            BuyerId ?? Guid.Empty,
            trimmedReason));

        return Result.Success();
    }

    public Result DeleteByAuthor(Guid actorUserId, DateTimeOffset nowUtc)
    {
        if (actorUserId == Guid.Empty || BuyerId != actorUserId)
        {
            return ReviewErrors.Forbidden;
        }

        if (Status == ReviewStatus.Deleted)
        {
            return ReviewErrors.AlreadyDeleted;
        }

        DateTimeOffset utcNow = nowUtc.ToUniversalTime();
        Status = ReviewStatus.Deleted;
        DeletedAtUtc = utcNow;
        UpdatedAtUtc = utcNow;
        return Result.Success();
    }

    public void Anonymize(DateTimeOffset nowUtc)
    {
        if (IsAnonymized && BuyerId is null)
        {
            return;
        }

        BuyerId = null;
        IsAnonymized = true;
        AuthorDisplayName = AnonymizedAuthorDisplayName;
        UpdatedAtUtc = nowUtc.ToUniversalTime();
    }
}
