using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Catalog.Application.IntegrationEventHandlers;
using Orbit.Modules.Catalog.Application.Products.SearchListings;

namespace Orbit.Modules.Catalog.Application.Tests.IntegrationEventHandlers;

public sealed class OnReviewPublishedHandlerTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task HandleAsync_ValidReview_InvalidatesListingCache()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid productId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        RecordingCacheInvalidator invalidator = new();

        OnReviewPublishedHandler handler = new(
            invalidator,
            NullLogger<OnReviewPublishedHandler>.Instance);

        ReviewPublishedEventPayload payload = new(
            Guid.CreateVersion7(),
            FixedNow,
            Guid.CreateVersion7(),
            productId,
            storeId,
            Rating: 5);

        await handler.HandleAsync(CreateContext(payload), ct);

        Assert.Single(invalidator.InvalidatedProducts);
        Assert.Equal((productId, storeId, (Guid?)null), invalidator.InvalidatedProducts[0]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public async Task HandleAsync_OutOfRangeRating_ThrowsNonRetryable(int rating)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        RecordingCacheInvalidator invalidator = new();
        OnReviewPublishedHandler handler = new(
            invalidator,
            NullLogger<OnReviewPublishedHandler>.Instance);

        ReviewPublishedEventPayload payload = new(
            Guid.CreateVersion7(),
            FixedNow,
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            rating);

        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(
            () => handler.HandleAsync(CreateContext(payload), ct));
    }

    [Fact]
    public async Task HandleAsync_EmptyProductId_ThrowsNonRetryable()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        RecordingCacheInvalidator invalidator = new();
        OnReviewPublishedHandler handler = new(
            invalidator,
            NullLogger<OnReviewPublishedHandler>.Instance);

        ReviewPublishedEventPayload payload = new(
            Guid.CreateVersion7(),
            FixedNow,
            Guid.CreateVersion7(),
            Guid.Empty,
            Guid.CreateVersion7(),
            Rating: 4);

        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(
            () => handler.HandleAsync(CreateContext(payload), ct));
    }

    private static ConsumeContext<ReviewPublishedEventPayload> CreateContext(ReviewPublishedEventPayload payload) =>
        new(
            payload,
            payload.EventId,
            OnReviewPublishedHandler.EventType,
            Version: 1,
            payload.OccurredAt,
            AggregateId: payload.ReviewId.ToString(),
            AggregateVersion: 1,
            null,
            null,
            null,
            0,
            5);

    private sealed class RecordingCacheInvalidator : IListingCacheInvalidator
    {
        public List<(Guid ProductId, Guid StoreId, Guid? CategoryId)> InvalidatedProducts { get; } = [];

        public Task<long> InvalidateTagsAsync(
            IReadOnlyCollection<string> tags,
            CancellationToken cancellationToken) => Task.FromResult(0L);

        public Task<long> InvalidateProductAsync(
            Guid productId,
            Guid storeId,
            Guid? categoryId,
            CancellationToken cancellationToken)
        {
            InvalidatedProducts.Add((productId, storeId, categoryId));
            return Task.FromResult(1L);
        }
    }
}
