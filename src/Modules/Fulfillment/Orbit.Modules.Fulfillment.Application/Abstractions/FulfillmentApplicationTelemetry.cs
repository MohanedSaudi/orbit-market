using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.Extensions.Logging;

namespace Orbit.Modules.Fulfillment.Application.Abstractions;

internal static partial class FulfillmentApplicationTelemetry
{
    public const string SourceName = "Orbit.Modules.Fulfillment";

    public static readonly ActivitySource ActivitySource = new(SourceName);

    public static readonly Meter Meter = new(SourceName);

    public static readonly Counter<long> Operations = Meter.CreateCounter<long>(
        "orbit.fulfillment.operations",
        unit: "{operation}",
        description: "Count of Fulfillment operations by operation name and outcome.");

    [LoggerMessage(
        EventId = 6100,
        Level = LogLevel.Information,
        Message = "Materialized PendingShipment {PendingShipmentId} for SubOrder {SubOrderId} (Store {StoreId}) from OrderConfirmed event {EventId}.")]
    public static partial void PendingShipmentMaterialized(
        ILogger logger,
        Guid pendingShipmentId,
        Guid subOrderId,
        Guid storeId,
        Guid eventId);

    [LoggerMessage(
        EventId = 6101,
        Level = LogLevel.Information,
        Message = "Skipped OrderConfirmed event {EventId} for SubOrder {SubOrderId}: PendingShipment {PendingShipmentId} already materialized (outcome={Outcome}).")]
    public static partial void OrderConfirmedSkipped(
        ILogger logger,
        Guid eventId,
        Guid subOrderId,
        Guid pendingShipmentId,
        string outcome);
}
