using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Domain.Payouts;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Payments.Application.IntegrationEventHandlers;

/// <summary>
/// Lifts the suspension payout and escrow-release hold when a vendor store is reinstated.
/// Bank-detail cooling-off periods remain enforced independently.
/// </summary>
internal sealed class OnVendorReinstatedHandler(
    IVendorPayoutHoldRepository payoutHoldRepository,
    TimeProvider timeProvider,
    ILogger<OnVendorReinstatedHandler> logger) : IIntegrationEventHandler<VendorReinstatedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<VendorReinstatedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        VendorReinstatedIntegrationEvent message = context.Message;
        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.on_vendor_reinstated");
        activity?.SetTag("orbit.payments.event_id", context.EventId);
        activity?.SetTag("orbit.payments.vendor_id", message.StoreId);
        activity?.SetTag("orbit.payments.aggregate_version", context.AggregateVersion);

        if (message.StoreId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("VendorReinstated event contained an empty StoreId.");
        }

        long incomingVersion = Math.Max(0, context.AggregateVersion);
        VendorPayoutHold? hold = await payoutHoldRepository
            .GetByVendorIdAsync(message.StoreId, cancellationToken)
            .ConfigureAwait(false);

        if (hold is null)
        {
            hold = VendorPayoutHold.CreateReleased(message.StoreId, incomingVersion, timeProvider);
            await payoutHoldRepository.AddAsync(hold, cancellationToken).ConfigureAwait(false);
        }
        else if (!hold.Release(incomingVersion, timeProvider))
        {
            PaymentsApplicationTelemetry.VendorPayoutHoldEvents.Add(
                1,
                new KeyValuePair<string, object?>("event_type", VendorEventTypes.VendorReinstated),
                new KeyValuePair<string, object?>("outcome", "ignored_stale"));
            PaymentsApplicationTelemetry.StaleVendorEventIgnored(
                logger,
                VendorEventTypes.VendorReinstated,
                context.EventId,
                message.StoreId,
                incomingVersion,
                hold.SourceAggregateVersion);
            return;
        }

        PaymentsApplicationTelemetry.VendorPayoutHoldEvents.Add(
            1,
            new KeyValuePair<string, object?>("event_type", VendorEventTypes.VendorReinstated),
            new KeyValuePair<string, object?>("outcome", "released"));
        PaymentsApplicationTelemetry.VendorPayoutHoldReleased(logger, message.StoreId, context.EventId);
    }
}
