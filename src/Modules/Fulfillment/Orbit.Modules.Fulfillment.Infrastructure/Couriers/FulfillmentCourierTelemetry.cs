using System.Diagnostics.Metrics;

using Microsoft.Extensions.Logging;

using Orbit.Modules.Fulfillment.Application.Abstractions;

namespace Orbit.Modules.Fulfillment.Infrastructure.Couriers;

internal static partial class FulfillmentCourierTelemetry
{
    public static readonly Counter<long> CourierCalls = FulfillmentApplicationTelemetry.Meter.CreateCounter<long>(
        "orbit.fulfillment.courier_calls",
        unit: "{call}",
        description: "Count of courier ACL booking calls by carrier, mode, and outcome.");

    public static readonly Counter<long> WebhookVerifications = FulfillmentApplicationTelemetry.Meter.CreateCounter<long>(
        "orbit.fulfillment.courier_webhook_verifications",
        unit: "{webhook}",
        description: "Count of courier webhook HMAC verification outcomes.");

    [LoggerMessage(
        EventId = 6110,
        Level = LogLevel.Warning,
        Message = "Courier booking call failed for carrier {CarrierCode} (mode={Mode}, reason={Reason}).")]
    public static partial void CourierCallFailed(ILogger logger, string carrierCode, string mode, string reason);

    [LoggerMessage(
        EventId = 6111,
        Level = LogLevel.Warning,
        Message = "Courier {CarrierCode} booking failed; falling back to MANUAL tracking for SubOrder {SubOrderId}.")]
    public static partial void ManualFallbackApplied(ILogger logger, string carrierCode, Guid subOrderId);

    [LoggerMessage(
        EventId = 6112,
        Level = LogLevel.Warning,
        Message = "Rejected courier webhook for carrier {CarrierCode} (reason={Reason}).")]
    public static partial void WebhookRejected(ILogger logger, string carrierCode, string reason);
}
