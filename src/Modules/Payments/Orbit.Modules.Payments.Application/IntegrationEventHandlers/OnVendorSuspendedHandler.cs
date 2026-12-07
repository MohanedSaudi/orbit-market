using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Domain.Payouts;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Payments.Application.IntegrationEventHandlers;

/// <summary>
/// Places an active payout and escrow-release hold on a suspended vendor store.
/// </summary>
internal sealed class OnVendorSuspendedHandler(
    IVendorPayoutHoldRepository payoutHoldRepository,
    TimeProvider timeProvider,
    ILogger<OnVendorSuspendedHandler> logger) : IIntegrationEventHandler<VendorSuspendedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<VendorSuspendedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        VendorSuspendedIntegrationEvent message = context.Message;
        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.on_vendor_suspended");
        activity?.SetTag("orbit.payments.event_id", context.EventId);
        activity?.SetTag("orbit.payments.vendor_id", message.StoreId);
        activity?.SetTag("orbit.payments.aggregate_version", context.AggregateVersion);

        if (message.StoreId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("VendorSuspended event contained an empty StoreId.");
        }

        long incomingVersion = Math.Max(0, context.AggregateVersion);
        VendorPayoutHold? hold = await payoutHoldRepository
            .GetByVendorIdAsync(message.StoreId, cancellationToken)
            .ConfigureAwait(false);

        if (hold is null)
        {
            hold = VendorPayoutHold.CreateHeld(message.StoreId, message.Reason, incomingVersion, timeProvider);
            await payoutHoldRepository.AddAsync(hold, cancellationToken).ConfigureAwait(false);
        }
        else if (!hold.Hold(message.Reason, incomingVersion, timeProvider))
        {
            PaymentsApplicationTelemetry.VendorPayoutHoldEvents.Add(
                1,
                new KeyValuePair<string, object?>("event_type", VendorEventTypes.VendorSuspended),
                new KeyValuePair<string, object?>("outcome", "ignored_stale"));
            PaymentsApplicationTelemetry.StaleVendorEventIgnored(
                logger,
                VendorEventTypes.VendorSuspended,
                context.EventId,
                message.StoreId,
                incomingVersion,
                hold.SourceAggregateVersion);
            return;
        }

        PaymentsApplicationTelemetry.VendorPayoutHoldEvents.Add(
            1,
            new KeyValuePair<string, object?>("event_type", VendorEventTypes.VendorSuspended),
            new KeyValuePair<string, object?>("outcome", "held"));
        PaymentsApplicationTelemetry.VendorPayoutHeld(
            logger,
            message.StoreId,
            context.EventId,
            hold.Reason ?? string.Empty);
    }
}
