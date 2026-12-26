using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Catalog.Application.Products.SearchListings;
using Orbit.Modules.Reviews.Contracts.IntegrationEvents;

namespace Orbit.Modules.Catalog.Application.IntegrationEventHandlers;

internal sealed class OnReviewPublishedHandler(
    IListingCacheInvalidator cacheInvalidator,
    ILogger<OnReviewPublishedHandler> logger,
    IConsumerPostCommitScheduler? postCommitScheduler = null) : IIntegrationEventHandler<ReviewPublishedIntegrationEvent>
{
    public const string EventType = ReviewEventTypes.ReviewPublished;

    public async Task HandleAsync(
        ConsumeContext<ReviewPublishedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        ReviewPublishedIntegrationEvent message = context.Message;
        using Activity? activity = ListingReadCopyTelemetry.ActivitySource.StartActivity("catalog.on_review_published");
        activity?.SetTag("orbit.catalog.event_id", context.EventId);
        activity?.SetTag("orbit.catalog.product_id", message.ProductId);
        activity?.SetTag("orbit.catalog.store_id", message.StoreId);
        activity?.SetTag("orbit.catalog.review_id", message.ReviewId);

        if (message.EventId == Guid.Empty ||
            message.ReviewId == Guid.Empty ||
            message.ProductId == Guid.Empty ||
            message.StoreId == Guid.Empty ||
            message.Rating is < 1 or > 5)
        {
            throw new NonRetryableIntegrationEventException(
                "ReviewPublished event has empty identifiers or out-of-range Rating (1..5).");
        }

        await ListingCacheInvalidationHelper
            .ScheduleOrInvalidateAsync(
                cacheInvalidator,
                postCommitScheduler,
                message.ProductId,
                message.StoreId,
                categoryId: null,
                cancellationToken)
            .ConfigureAwait(false);

        ListingReadCopyTelemetry.ReadCopyConsumerEvents.Add(
            1,
            new KeyValuePair<string, object?>("event_type", EventType),
            new KeyValuePair<string, object?>("outcome", "updated"));
        ListingReadCopyTelemetry.ReadCopyEventProcessed(
            logger,
            EventType,
            context.EventId,
            message.ReviewId,
            message.ProductId,
            "updated");
    }
}
