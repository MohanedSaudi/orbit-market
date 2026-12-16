using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Reviews.Tests;

public sealed class ReviewDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_ValidDeliveredReview_StartsPendingAndRaisesReviewSubmittedDomainEvent()
    {
        FakeTimeProvider clock = new(Now);
        Guid orderLineId = Guid.CreateVersion7(Now);
        Guid subOrderId = Guid.CreateVersion7(Now);
        Guid productId = Guid.CreateVersion7(Now);
        Guid variantId = Guid.CreateVersion7(Now);
        Guid storeId = Guid.CreateVersion7(Now);
        Guid buyerId = Guid.CreateVersion7(Now);

        Result<Review> result = Review.Create(
            orderLineId,
            subOrderId,
            productId,
            variantId,
            storeId,
            buyerId,
            authorDisplayName: "  Mona  ",
            rating: 5,
            title: "  Great quality  ",
            body: "  Delivered on time and works as expected.  ",
            clock);

        Assert.True(result.IsSuccess);
        Review review = result.Value;
        Assert.Equal(ReviewStatus.Pending, review.Status);
        Assert.Equal(orderLineId, review.OrderLineId);
        Assert.Equal(productId, review.ProductId);
        Assert.Equal(buyerId, review.BuyerId);
        Assert.Equal("Mona", review.AuthorDisplayName);
        Assert.False(review.IsAnonymized);
        Assert.Equal(5, review.Rating);
        Assert.Equal("Great quality", review.Title);
        Assert.Equal("Delivered on time and works as expected.", review.Body);
        Assert.Equal(Now, review.CreatedAtUtc);

        ReviewSubmittedDomainEvent domainEvent = Assert.Single(review.DomainEvents.OfType<ReviewSubmittedDomainEvent>());
        Assert.Equal(review.Id.Value, domainEvent.ReviewId);
        Assert.Equal(productId, domainEvent.ProductId);
        Assert.Equal(storeId, domainEvent.StoreId);
        Assert.Equal(buyerId, domainEvent.BuyerId);
        Assert.Equal(5, domainEvent.Rating);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    [InlineData(-1)]
    public void Create_InvalidRating_ReturnsValidationError(int invalidRating)
    {
        FakeTimeProvider clock = new(Now);
        Result<Review> result = Review.Create(
            Guid.CreateVersion7(Now),
            Guid.CreateVersion7(Now),
            Guid.CreateVersion7(Now),
            Guid.CreateVersion7(Now),
            Guid.CreateVersion7(Now),
            Guid.CreateVersion7(Now),
            null,
            invalidRating,
            "Title",
            "Body text",
            clock);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
    }

    [Fact]
    public void Approve_And_Reject_EnforcePendingState_AndRaiseExpectedDomainEvents()
    {
        FakeTimeProvider clock = new(Now);
        Review pending1 = CreateSampleReview(clock);
        Guid moderatorId = Guid.CreateVersion7(Now);

        clock.Advance(TimeSpan.FromMinutes(5));
        Result approveResult = pending1.Approve(moderatorId, clock.GetUtcNow());

        Assert.True(approveResult.IsSuccess);
        Assert.Equal(ReviewStatus.Approved, pending1.Status);
        Assert.Equal(moderatorId, pending1.ModeratedByUserId);
        Assert.Single(pending1.DomainEvents.OfType<ReviewPublishedDomainEvent>());

        Result secondModeration = pending1.Reject(moderatorId, "Duplicate", clock.GetUtcNow());
        Assert.True(secondModeration.IsFailure);
        Assert.Equal(ErrorType.Conflict, secondModeration.Error.Type);

        Review pending2 = CreateSampleReview(clock);
        Result emptyReason = pending2.Reject(moderatorId, "   ", clock.GetUtcNow());
        Assert.True(emptyReason.IsFailure);
        Assert.Equal(ErrorType.Validation, emptyReason.Error.Type);

        Result rejectResult = pending2.Reject(moderatorId, "Contains spam", clock.GetUtcNow());
        Assert.True(rejectResult.IsSuccess);
        Assert.Equal(ReviewStatus.Rejected, pending2.Status);
        Assert.Equal("Contains spam", pending2.ModerationReason);
        ReviewRejectedDomainEvent rejectedEvent = Assert.Single(pending2.DomainEvents.OfType<ReviewRejectedDomainEvent>());
        Assert.Equal("Contains spam", rejectedEvent.Reason);
    }

    [Fact]
    public void Anonymize_ClearsBuyerIdAndReplacesAuthorDisplayName()
    {
        FakeTimeProvider clock = new(Now);
        Review review = CreateSampleReview(clock);

        clock.Advance(TimeSpan.FromHours(1));
        review.Anonymize(clock.GetUtcNow());

        Assert.Null(review.BuyerId);
        Assert.True(review.IsAnonymized);
        Assert.Equal("Deleted User", review.AuthorDisplayName);
        Assert.Equal(clock.GetUtcNow(), review.UpdatedAtUtc);
    }

    [Fact]
    public void DeleteByAuthor_EnforcesOwnershipAndMarksDeleted()
    {
        FakeTimeProvider clock = new(Now);
        Guid ownerId = Guid.CreateVersion7(Now);
        Guid strangerId = Guid.CreateVersion7(Now);
        Review review = CreateSampleReview(clock, ownerId);

        Result forbidden = review.DeleteByAuthor(strangerId, clock.GetUtcNow());
        Assert.True(forbidden.IsFailure);
        Assert.Equal(ErrorType.Forbidden, forbidden.Error.Type);

        Result deleted = review.DeleteByAuthor(ownerId, clock.GetUtcNow());
        Assert.True(deleted.IsSuccess);
        Assert.Equal(ReviewStatus.Deleted, review.Status);
        Assert.Equal(clock.GetUtcNow(), review.DeletedAtUtc);

        Result alreadyDeleted = review.DeleteByAuthor(ownerId, clock.GetUtcNow());
        Assert.True(alreadyDeleted.IsFailure);
        Assert.Equal(ErrorType.Conflict, alreadyDeleted.Error.Type);
    }

    private static Review CreateSampleReview(FakeTimeProvider clock, Guid? buyerId = null) =>
        Review.Create(
            Guid.CreateVersion7(clock.GetUtcNow()),
            Guid.CreateVersion7(clock.GetUtcNow()),
            Guid.CreateVersion7(clock.GetUtcNow()),
            Guid.CreateVersion7(clock.GetUtcNow()),
            Guid.CreateVersion7(clock.GetUtcNow()),
            buyerId ?? Guid.CreateVersion7(clock.GetUtcNow()),
            "Buyer",
            4,
            "Solid item",
            "Works cleanly.",
            clock).Value;
}
