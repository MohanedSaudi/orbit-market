using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Application.Observability;
using Orbit.Modules.Vendors.Application.Tiers;
using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Application.IntegrationEventHandlers;

internal sealed class OnLineCancelledHandler(
    IVendorMetricEventStore metricStore,
    ILogger<OnLineCancelledHandler> logger) : IIntegrationEventHandler<LineCancelledIntegrationEvent>
{
    public async Task HandleAsync(ConsumeContext<LineCancelledIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        LineCancelledIntegrationEvent msg = context.Message;
        using Activity? activity = VendorsTelemetry.ActivitySource.StartActivity("vendors.on_line_cancelled");
        activity?.SetTag("orbit.vendors.store_id", msg.StoreId);

        if (msg.EventId == Guid.Empty || msg.StoreId == Guid.Empty || msg.SubOrderId == Guid.Empty || msg.OrderLineId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("LineCancelled event has empty EventId, StoreId, SubOrderId, or OrderLineId.");
        }

        bool inserted = await metricStore.RecordAsync(
            new VendorMetricEvent(msg.EventId, StoreId.From(msg.StoreId), VendorMetricKind.LineCancelled, msg.OccurredAt.ToUniversalTime(), msg.SubOrderId),
            cancellationToken).ConfigureAwait(false);

        VendorsTelemetry.MetricEventsRecorded.Add(1, new KeyValuePair<string, object?>("kind", "line_cancelled"), new KeyValuePair<string, object?>("outcome", inserted ? "recorded" : "duplicate"));
        VendorsLog.MetricEventProcessed(logger, msg.EventId, nameof(VendorMetricKind.LineCancelled), msg.StoreId, inserted);
    }
}
