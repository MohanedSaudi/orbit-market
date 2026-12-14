using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Application.Observability;
using Orbit.Modules.Vendors.Application.Tiers;
using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Application.IntegrationEventHandlers;

internal sealed class OnOrderCompletedHandler(
    IVendorMetricEventStore metricStore,
    ILogger<OnOrderCompletedHandler> logger) : IIntegrationEventHandler<OrderCompletedIntegrationEvent>
{
    public async Task HandleAsync(ConsumeContext<OrderCompletedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        OrderCompletedIntegrationEvent msg = context.Message;
        using Activity? activity = VendorsTelemetry.ActivitySource.StartActivity("vendors.on_order_completed");
        activity?.SetTag("orbit.vendors.store_id", msg.StoreId);

        if (msg.EventId == Guid.Empty || msg.StoreId == Guid.Empty || msg.SubOrderId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("OrderCompleted event has empty EventId, StoreId, or SubOrderId.");
        }

        bool inserted = await metricStore.RecordAsync(
            new VendorMetricEvent(msg.EventId, StoreId.From(msg.StoreId), VendorMetricKind.OrderCompleted, msg.OccurredAt.ToUniversalTime(), msg.SubOrderId),
            cancellationToken).ConfigureAwait(false);

        VendorsTelemetry.MetricEventsRecorded.Add(1, new KeyValuePair<string, object?>("kind", "order_completed"), new KeyValuePair<string, object?>("outcome", inserted ? "recorded" : "duplicate"));
        VendorsLog.MetricEventProcessed(logger, msg.EventId, nameof(VendorMetricKind.OrderCompleted), msg.StoreId, inserted);
    }
}
