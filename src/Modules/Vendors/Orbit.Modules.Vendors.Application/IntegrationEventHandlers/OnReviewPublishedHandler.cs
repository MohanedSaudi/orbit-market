using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Reviews.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Application.Observability;
using Orbit.Modules.Vendors.Application.Tiers;
using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Application.IntegrationEventHandlers;

internal sealed class OnReviewPublishedHandler(
    IVendorMetricEventStore metricStore,
    ILogger<OnReviewPublishedHandler> logger) : IIntegrationEventHandler<ReviewPublishedIntegrationEvent>
{
    public const string EventType = ReviewEventTypes.ReviewPublished;

    public async Task HandleAsync(ConsumeContext<ReviewPublishedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ReviewPublishedIntegrationEvent msg = context.Message;
        using Activity? activity = VendorsTelemetry.ActivitySource.StartActivity("vendors.on_review_published");
        activity?.SetTag("orbit.vendors.store_id", msg.StoreId);

        if (msg.EventId == Guid.Empty || msg.ReviewId == Guid.Empty || msg.StoreId == Guid.Empty || msg.Rating is < 1 or > 5)
        {
            throw new NonRetryableIntegrationEventException("ReviewPublished event has empty identifiers or out-of-range Rating (1..5).");
        }

        bool inserted = await metricStore.RecordAsync(
            new VendorMetricEvent(msg.EventId, StoreId.From(msg.StoreId), VendorMetricKind.ReviewPublished, msg.OccurredAt.ToUniversalTime(), Rating: msg.Rating),
            cancellationToken).ConfigureAwait(false);

        VendorsTelemetry.MetricEventsRecorded.Add(1, new KeyValuePair<string, object?>("kind", "review_published"), new KeyValuePair<string, object?>("outcome", inserted ? "recorded" : "duplicate"));
        VendorsLog.MetricEventProcessed(logger, msg.EventId, nameof(VendorMetricKind.ReviewPublished), msg.StoreId, inserted);
    }
}
