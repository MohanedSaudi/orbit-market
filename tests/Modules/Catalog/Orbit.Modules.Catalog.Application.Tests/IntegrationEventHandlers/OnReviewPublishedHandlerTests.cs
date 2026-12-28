using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.Modules.Catalog.Application.IntegrationEventHandlers;
using Orbit.Modules.Catalog.Application.Products.SearchListings;
using Orbit.Modules.Catalog.Infrastructure.Messaging;
using Orbit.Modules.Reviews.Contracts.IntegrationEvents;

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
            new StubListingReadCopyRepository(),
            invalidator,
            NullLogger<OnReviewPublishedHandler>.Instance);

        ReviewPublishedIntegrationEvent payload = new(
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
            new StubListingReadCopyRepository(),
            invalidator,
            NullLogger<OnReviewPublishedHandler>.Instance);

        ReviewPublishedIntegrationEvent payload = new(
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
            new StubListingReadCopyRepository(),
            invalidator,
            NullLogger<OnReviewPublishedHandler>.Instance);

        ReviewPublishedIntegrationEvent payload = new(
            Guid.CreateVersion7(),
            FixedNow,
            Guid.CreateVersion7(),
            Guid.Empty,
            Guid.CreateVersion7(),
            Rating: 4);

        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(
            () => handler.HandleAsync(CreateContext(payload), ct));
    }

    [Fact]
    public void AddCatalogConsumers_WiresReviewsQueueAndOfficialReviewPublishedContract()
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton<IListingReadCopyRepository, StubListingReadCopyRepository>();
        services.AddSingleton<IListingCacheInvalidator, RecordingCacheInvalidator>();
        services.AddCatalogConsumers();

        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();

        IIntegrationEventHandler<ReviewPublishedIntegrationEvent> handler =
            scope.ServiceProvider.GetRequiredService<IIntegrationEventHandler<ReviewPublishedIntegrationEvent>>();
        Assert.IsType<OnReviewPublishedHandler>(handler);

        IReadOnlyList<ConsumerQueueRegistration> queues = [.. provider.GetServices<ConsumerQueueRegistration>()];
        ConsumerQueueRegistration reviewsQueue = Assert.Single(queues, q => q.QueueName == CatalogConsumers.ReviewsQueueName);
        Assert.Equal("reviews", reviewsQueue.PublisherModule);
        Assert.Contains(ReviewEventTypes.ReviewPublished, reviewsQueue.RoutingKeys);

        IntegrationEventTypeRegistry registry = new();
        registry.RegisterCatalogConsumedEvents();
        Assert.True(registry.TryResolve(ReviewEventTypes.ReviewPublished, 1, out Type? resolved));
        Assert.Equal(typeof(ReviewPublishedIntegrationEvent), resolved);
    }

    private static ConsumeContext<ReviewPublishedIntegrationEvent> CreateContext(ReviewPublishedIntegrationEvent payload) =>
        new(
            payload,
            payload.EventId,
            ReviewEventTypes.ReviewPublished,
            Version: 1,
            payload.OccurredAt,
            AggregateId: payload.ReviewId.ToString(),
            AggregateVersion: 1,
            null,
            null,
            null,
            0,
            5);

    private sealed class StubListingReadCopyRepository : IListingReadCopyRepository
    {
        public Task<ListingReadCopyUpdateResult> ApplyPriceChangeAsync(Guid skuId, Guid storeId, long newUnitPriceMinorUnits, string currencyCode, long aggregateVersion, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<ListingReadCopyUpdateResult> ApplyStockAvailabilityAsync(Guid skuId, Guid storeId, int availableAfter, long aggregateVersion, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<ListingReadCopyUpdateResult> ApplyReviewPublishedAsync(Guid productId, Guid storeId, Guid reviewId, int rating, CancellationToken cancellationToken)
            => Task.FromResult(new ListingReadCopyUpdateResult(ListingReadCopyUpdateStatus.Updated, productId, storeId, null, 1));
    }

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
