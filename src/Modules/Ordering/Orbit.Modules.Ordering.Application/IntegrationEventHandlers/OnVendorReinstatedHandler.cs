using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Ordering.Application.Orders;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Ordering.Application.IntegrationEventHandlers;

/// <summary>
/// Handles <see cref="VendorReinstatedIntegrationEvent"/> by marking the store active in Ordering's local
/// read copy and clearing vendor-suspension review holds on eligible unshipped <see cref="SubOrder"/>s.
/// </summary>
internal sealed class OnVendorReinstatedHandler(
    IVendorStoreStatusRepository vendorStoreStatusRepository,
    ISubOrderRepository subOrderRepository,
    TimeProvider timeProvider,
    ILogger<OnVendorReinstatedHandler> logger) : IIntegrationEventHandler<VendorReinstatedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<VendorReinstatedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        VendorReinstatedIntegrationEvent message = context.Message;
        using Activity? activity = OrderTelemetry.ActivitySource.StartActivity("ordering.on_vendor_reinstated");
        activity?.SetTag("orbit.ordering.event_id", context.EventId);
        activity?.SetTag("orbit.ordering.store_id", message.StoreId);
        activity?.SetTag("orbit.ordering.aggregate_version", context.AggregateVersion);

        if (message.StoreId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("VendorReinstated event contained an empty StoreId.");
        }

        long incomingVersion = Math.Max(0, context.AggregateVersion);
        VendorStoreStatus? status = await vendorStoreStatusRepository
            .GetByStoreIdAsync(message.StoreId, cancellationToken)
            .ConfigureAwait(false);

        if (status is null)
        {
            status = VendorStoreStatus.CreateActive(message.StoreId, incomingVersion, timeProvider);
            await vendorStoreStatusRepository.AddAsync(status, cancellationToken).ConfigureAwait(false);
        }
        else if (!status.Reinstate(incomingVersion, timeProvider))
        {
            OrderTelemetry.VendorSuspensionEventsCounter.Add(
                1,
                new KeyValuePair<string, object?>("event_type", VendorEventTypes.VendorReinstated),
                new KeyValuePair<string, object?>("outcome", "ignored_stale"));
            OrderTelemetry.StaleVendorEventIgnored(
                logger,
                VendorEventTypes.VendorReinstated,
                context.EventId,
                message.StoreId,
                incomingVersion,
                status.SourceAggregateVersion);
            return;
        }

        IReadOnlyList<SubOrder> unshipped = await subOrderRepository
            .GetUnshippedByStoreIdAsync(message.StoreId, cancellationToken)
            .ConfigureAwait(false);

        int clearedCount = 0;
        foreach (SubOrder subOrder in unshipped)
        {
            if (subOrder.ClearVendorSuspensionReviewFlag(timeProvider))
            {
                clearedCount++;
            }
        }

        activity?.SetTag("orbit.ordering.cleared_sub_orders", clearedCount);
        OrderTelemetry.VendorSuspensionEventsCounter.Add(
            1,
            new KeyValuePair<string, object?>("event_type", VendorEventTypes.VendorReinstated),
            new KeyValuePair<string, object?>("outcome", "reinstated"));
        OrderTelemetry.VendorReinstatedProcessed(logger, message.StoreId, context.EventId, clearedCount);
    }
}
