using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Ordering.Application.Orders;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Ordering.Application.IntegrationEventHandlers;

/// <summary>
/// Handles <see cref="VendorSuspendedIntegrationEvent"/> by marking the store suspended in Ordering's local
/// read copy (blocking new checkouts) and flagging all open unshipped <see cref="SubOrder"/>s for review.
/// </summary>
internal sealed class OnVendorSuspendedHandler(
    IVendorStoreStatusRepository vendorStoreStatusRepository,
    ISubOrderRepository subOrderRepository,
    TimeProvider timeProvider,
    ILogger<OnVendorSuspendedHandler> logger) : IIntegrationEventHandler<VendorSuspendedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<VendorSuspendedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        VendorSuspendedIntegrationEvent message = context.Message;
        using Activity? activity = OrderTelemetry.ActivitySource.StartActivity("ordering.on_vendor_suspended");
        activity?.SetTag("orbit.ordering.event_id", context.EventId);
        activity?.SetTag("orbit.ordering.store_id", message.StoreId);
        activity?.SetTag("orbit.ordering.aggregate_version", context.AggregateVersion);

        if (message.StoreId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("VendorSuspended event contained an empty StoreId.");
        }

        long incomingVersion = Math.Max(0, context.AggregateVersion);
        VendorStoreStatus? status = await vendorStoreStatusRepository
            .GetByStoreIdAsync(message.StoreId, cancellationToken)
            .ConfigureAwait(false);

        if (status is null)
        {
            status = VendorStoreStatus.CreateSuspended(message.StoreId, message.Reason, incomingVersion, timeProvider);
            await vendorStoreStatusRepository.AddAsync(status, cancellationToken).ConfigureAwait(false);
        }
        else if (!status.Suspend(message.Reason, incomingVersion, timeProvider))
        {
            OrderTelemetry.VendorSuspensionEventsCounter.Add(
                1,
                new KeyValuePair<string, object?>("event_type", VendorEventTypes.VendorSuspended),
                new KeyValuePair<string, object?>("outcome", "ignored_stale"));
            OrderTelemetry.StaleVendorEventIgnored(
                logger,
                VendorEventTypes.VendorSuspended,
                context.EventId,
                message.StoreId,
                incomingVersion,
                status.SourceAggregateVersion);
            return;
        }

        string flagReason = BuildFlagReason(message.Reason);
        IReadOnlyList<SubOrder> unshipped = await subOrderRepository
            .GetUnshippedByStoreIdAsync(message.StoreId, cancellationToken)
            .ConfigureAwait(false);

        int flaggedCount = 0;
        foreach (SubOrder subOrder in unshipped)
        {
            if (subOrder.FlagForReview(flagReason, timeProvider))
            {
                flaggedCount++;
            }
        }

        activity?.SetTag("orbit.ordering.flagged_sub_orders", flaggedCount);
        OrderTelemetry.VendorSuspensionEventsCounter.Add(
            1,
            new KeyValuePair<string, object?>("event_type", VendorEventTypes.VendorSuspended),
            new KeyValuePair<string, object?>("outcome", "suspended"));
        OrderTelemetry.VendorSuspendedProcessed(logger, message.StoreId, context.EventId, flaggedCount);
    }

    private static string BuildFlagReason(string? vendorReason)
    {
        string raw = string.IsNullOrWhiteSpace(vendorReason)
            ? $"{SubOrder.VendorSuspendedFlagPrefix} Store suspended."
            : $"{SubOrder.VendorSuspendedFlagPrefix} {vendorReason.Trim()}";

        return raw.Length <= SubOrder.MaxReviewFlagReasonLength
            ? raw
            : raw[..SubOrder.MaxReviewFlagReasonLength];
    }
}
