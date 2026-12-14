using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Application.Observability;
using Orbit.Modules.Vendors.Application.Tiers;
using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Application.IntegrationEventHandlers;

internal sealed class OnReturnCompletedHandler(
    IVendorMetricEventStore metricStore,
    ILogger<OnReturnCompletedHandler> logger) : IIntegrationEventHandler<ReturnCompletedIntegrationEvent>
{
    public async Task HandleAsync(ConsumeContext<ReturnCompletedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ReturnCompletedIntegrationEvent msg = context.Message;
        using Activity? activity = VendorsTelemetry.ActivitySource.StartActivity("vendors.on_return_completed");
        activity?.SetTag("orbit.vendors.store_id", msg.StoreId);

        if (msg.EventId == Guid.Empty || msg.StoreId == Guid.Empty || msg.SubOrderId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("ReturnCompleted event has empty EventId, StoreId, or SubOrderId.");
        }

        bool inserted = await metricStore.RecordAsync(
            new VendorMetricEvent(msg.EventId, StoreId.From(msg.StoreId), VendorMetricKind.ReturnCompleted, msg.OccurredAt.ToUniversalTime(), msg.SubOrderId),
            cancellationToken).ConfigureAwait(false);

        VendorsTelemetry.MetricEventsRecorded.Add(1, new KeyValuePair<string, object?>("kind", "return_completed"), new KeyValuePair<string, object?>("outcome", inserted ? "recorded" : "duplicate"));
        VendorsLog.MetricEventProcessed(logger, msg.EventId, nameof(VendorMetricKind.ReturnCompleted), msg.StoreId, inserted);
    }
}
