using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Ordering.Application.Orders;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;

namespace Orbit.Modules.Ordering.Application.IntegrationEventHandlers;

/// <summary>
/// Handles <see cref="ChargebackOpenedIntegrationEvent"/> from Payments by flagging the affected
/// <see cref="SubOrder"/> for review with a <c>ChargebackOpened:</c> prefix (distinct from
/// <c>VendorSuspended:</c> so vendor reinstatement never clears an active dispute flag).
/// </summary>
internal sealed class OnChargebackOpenedHandler(
    ISubOrderRepository subOrderRepository,
    TimeProvider timeProvider,
    ILogger<OnChargebackOpenedHandler> logger) : IIntegrationEventHandler<ChargebackOpenedIntegrationEvent>
{
    public const string ChargebackFlagPrefix = SubOrder.ChargebackOpenedFlagPrefix;

    public async Task HandleAsync(
        ConsumeContext<ChargebackOpenedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        ChargebackOpenedIntegrationEvent message = context.Message;
        using Activity? activity = OrderTelemetry.ActivitySource.StartActivity("ordering.on_chargeback_opened");
        activity?.SetTag("orbit.ordering.event_id", context.EventId);
        activity?.SetTag("orbit.ordering.sub_order_id", message.SubOrderId);
        activity?.SetTag("orbit.ordering.chargeback_id", message.ChargebackId);

        if (message.SubOrderId == Guid.Empty || message.ChargebackId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException(
                "ChargebackOpened event contained an empty SubOrderId or ChargebackId.");
        }

        SubOrder? subOrder = await subOrderRepository
            .GetByIdAsync(SubOrderId.From(message.SubOrderId), cancellationToken)
            .ConfigureAwait(false);
        if (subOrder is null)
        {
            OrderTelemetry.ChargebackSubOrderMissing(logger, message.SubOrderId, message.ChargebackId, context.EventId);
            return;
        }

        string flagReason = BuildFlagReason(message.ChargebackId, message.ReasonCode, message.Reason);
        bool changed = subOrder.FlagForChargeback(flagReason, timeProvider);

        OrderTelemetry.ChargebackFlagsCounter.Add(
            1,
            new KeyValuePair<string, object?>("outcome", changed ? "flagged" : "already_flagged"));
        OrderTelemetry.SubOrderFlaggedForChargeback(
            logger,
            message.SubOrderId,
            message.ChargebackId,
            message.DisputedAmountMinorUnits,
            message.CurrencyCode,
            context.EventId);
    }

    private static string BuildFlagReason(Guid chargebackId, string? reasonCode, string? reason)
    {
        string normalizedCode = string.IsNullOrWhiteSpace(reasonCode) ? "dispute" : reasonCode.Trim();
        string normalizedReason = string.IsNullOrWhiteSpace(reason) ? "Chargeback opened." : reason.Trim();
        string raw = $"{ChargebackFlagPrefix} {chargebackId:D} [{normalizedCode}] {normalizedReason}";
        return raw.Length <= SubOrder.MaxReviewFlagReasonLength
            ? raw
            : raw[..SubOrder.MaxReviewFlagReasonLength];
    }
}
