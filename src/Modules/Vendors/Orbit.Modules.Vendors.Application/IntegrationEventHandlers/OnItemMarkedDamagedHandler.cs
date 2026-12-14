using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Application.Observability;
using Orbit.Modules.Vendors.Application.Tiers;
using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Application.IntegrationEventHandlers;

internal sealed class OnItemMarkedDamagedHandler(
    IVendorMetricEventStore metricStore,
    ILogger<OnItemMarkedDamagedHandler> logger) : IIntegrationEventHandler<ItemMarkedDamagedIntegrationEvent>
{
    public async Task HandleAsync(ConsumeContext<ItemMarkedDamagedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ItemMarkedDamagedIntegrationEvent msg = context.Message;
        using Activity? activity = VendorsTelemetry.ActivitySource.StartActivity("vendors.on_item_marked_damaged");
        activity?.SetTag("orbit.vendors.store_id", msg.StoreId);

        if (msg.EventId == Guid.Empty || msg.StoreId == Guid.Empty || msg.SubOrderId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("ItemMarkedDamaged event has empty EventId, StoreId, or SubOrderId.");
        }

        bool inserted = await metricStore.RecordAsync(
            new VendorMetricEvent(msg.EventId, StoreId.From(msg.StoreId), VendorMetricKind.ItemMarkedDamaged, msg.OccurredAt.ToUniversalTime(), msg.SubOrderId),
            cancellationToken).ConfigureAwait(false);

        VendorsTelemetry.MetricEventsRecorded.Add(1, new KeyValuePair<string, object?>("kind", "item_marked_damaged"), new KeyValuePair<string, object?>("outcome", inserted ? "recorded" : "duplicate"));
        VendorsLog.MetricEventProcessed(logger, msg.EventId, nameof(VendorMetricKind.ItemMarkedDamaged), msg.StoreId, inserted);
    }
}
