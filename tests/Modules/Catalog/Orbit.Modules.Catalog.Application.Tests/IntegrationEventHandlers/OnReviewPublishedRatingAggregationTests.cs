using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Catalog.Application.IntegrationEventHandlers;
using Orbit.Modules.Catalog.Application.Products.SearchListings;
using Orbit.Modules.Reviews.Contracts.IntegrationEvents;

namespace Orbit.Modules.Catalog.Application.Tests.IntegrationEventHandlers;

public sealed class OnReviewPublishedRatingAggregationTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task HandleAsync_PublishedReviews_UpdatesProductRatingIdempotentlyBeforeInvalidatingCache()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid productId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid categoryId = Guid.CreateVersion7();
        List<string> callOrder = [];

        FakeRatingReadCopyRepository readCopy = new(callOrder);
        readCopy.SeedProduct(productId, storeId, categoryId);
        RecordingCacheInvalidator invalidator = new(callOrder);

        OnReviewPublishedHandler handler = new(
            readCopy,
            invalidator,
            NullLogger<OnReviewPublishedHandler>.Instance);

        Guid review1 = Guid.CreateVersion7();
        await handler.HandleAsync(CreateContext(new(Guid.CreateVersion7(), FixedNow, review1, productId, storeId, Rating: 5)), ct);
        await handler.HandleAsync(CreateContext(new(Guid.CreateVersion7(), FixedNow, Guid.CreateVersion7(), productId, storeId, Rating: 3)), ct);

        Assert.Equal(2, readCopy.GetCount(productId));
        Assert.Equal(4.00m, readCopy.GetAverage(productId));
        Assert.Equal(["update_rating", "invalidate_cache", "update_rating", "invalidate_cache"], callOrder);
        Assert.Equal(categoryId, invalidator.InvalidatedProducts[0].CategoryId);
    }

    [Fact]
    public async Task HandleAsync_ProductNotFound_SkipsCacheInvalidation()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        List<string> callOrder = [];
        FakeRatingReadCopyRepository readCopy = new(callOrder);
        RecordingCacheInvalidator invalidator = new(callOrder);

        OnReviewPublishedHandler handler = new(
            readCopy,
            invalidator,
            NullLogger<OnReviewPublishedHandler>.Instance);

        await handler.HandleAsync(
            CreateContext(new(Guid.CreateVersion7(), FixedNow, Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Rating: 5)),
            ct);

        Assert.Empty(invalidator.InvalidatedProducts);
    }

    private static ConsumeContext<ReviewPublishedIntegrationEvent> CreateContext(ReviewPublishedIntegrationEvent payload) =>
        new(payload, payload.EventId, ReviewEventTypes.ReviewPublished, 1, payload.OccurredAt, payload.ReviewId.ToString(), 1, null, null, null, 0, 5);

    private sealed class FakeRatingReadCopyRepository(List<string> callOrder) : IListingReadCopyRepository
    {
        private readonly Dictionary<Guid, (Guid StoreId, Guid CategoryId, decimal Avg, int Count)> _products = [];

        public void SeedProduct(Guid productId, Guid storeId, Guid categoryId) =>
            _products[productId] = (storeId, categoryId, 0m, 0);

        public decimal GetAverage(Guid productId) => _products[productId].Avg;
        public int GetCount(Guid productId) => _products[productId].Count;

        public Task<ListingReadCopyUpdateResult> ApplyPriceChangeAsync(Guid skuId, Guid storeId, long newUnitPriceMinorUnits, string currencyCode, long aggregateVersion, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<ListingReadCopyUpdateResult> ApplyStockAvailabilityAsync(Guid skuId, Guid storeId, int availableAfter, long aggregateVersion, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<ListingReadCopyUpdateResult> ApplyReviewPublishedAsync(Guid productId, Guid storeId, Guid reviewId, int rating, CancellationToken cancellationToken)
        {
            callOrder.Add("update_rating");
            if (!_products.TryGetValue(productId, out (Guid StoreId, Guid CategoryId, decimal Avg, int Count) state) || state.StoreId != storeId)
            {
                return Task.FromResult(new ListingReadCopyUpdateResult(ListingReadCopyUpdateStatus.NotFound, null, null, null, 0));
            }

            int nextCount = state.Count + 1;
            decimal nextAvg = Math.Round(((state.Avg * state.Count) + rating) / nextCount, 2, MidpointRounding.AwayFromZero);
            _products[productId] = (state.StoreId, state.CategoryId, nextAvg, nextCount);
            return Task.FromResult(new ListingReadCopyUpdateResult(ListingReadCopyUpdateStatus.Updated, productId, storeId, state.CategoryId, nextCount));
        }
    }

    private sealed class RecordingCacheInvalidator(List<string> callOrder) : IListingCacheInvalidator
    {
        public List<(Guid ProductId, Guid StoreId, Guid? CategoryId)> InvalidatedProducts { get; } = [];

        public Task<long> InvalidateTagsAsync(IReadOnlyCollection<string> tags, CancellationToken cancellationToken) => Task.FromResult(0L);

        public Task<long> InvalidateProductAsync(Guid productId, Guid storeId, Guid? categoryId, CancellationToken cancellationToken)
        {
            callOrder.Add("invalidate_cache");
            InvalidatedProducts.Add((productId, storeId, categoryId));
            return Task.FromResult(1L);
        }
    }
}
