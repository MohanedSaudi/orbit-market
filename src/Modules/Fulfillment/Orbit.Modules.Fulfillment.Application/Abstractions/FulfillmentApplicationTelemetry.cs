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

    [LoggerMessage(
        EventId = 6102,
        Level = LogLevel.Information,
        Message = "Created Shipment {ShipmentId} for SubOrder {SubOrderId} (Store {StoreId}, Carrier {CarrierCode}, ManualFallback={IsManualFallback}).")]
    public static partial void ShipmentCreated(
        ILogger logger,
        Guid shipmentId,
        Guid subOrderId,
        Guid storeId,
        string carrierCode,
        bool isManualFallback);

    [LoggerMessage(
        EventId = 6103,
        Level = LogLevel.Warning,
        Message = "Denied Fulfillment {Operation} on Store {StoreId} for Actor {ActorUserId}.")]
    public static partial void StoreAccessDenied(
        ILogger logger,
        string operation,
        Guid storeId,
        Guid actorUserId);

    [LoggerMessage(
        EventId = 6104,
        Level = LogLevel.Information,
        Message = "Processed courier webhook from {CarrierCode} (Status={Status}, Outcome={Outcome}, ShipmentId={ShipmentId}).")]
    public static partial void CourierWebhookProcessed(
        ILogger logger,
        string carrierCode,
        string status,
        string outcome,
        Guid? shipmentId);

    [LoggerMessage(
        EventId = 6105,
        Level = LogLevel.Warning,
        Message = "Courier webhook from {CarrierCode} (Status={Status}) failed with error {ErrorCode}.")]
    public static partial void CourierWebhookFailed(
        ILogger logger,
        string carrierCode,
        string status,
        string errorCode);

    [LoggerMessage(
        EventId = 6106,
        Level = LogLevel.Information,
        Message = "Created return Shipment {ShipmentId} for SubOrder {SubOrderId} (Store {StoreId}, Carrier {CarrierCode}, ManualFallback={IsManualFallback}).")]
    public static partial void ReturnShipmentCreated(
        ILogger logger,
        Guid shipmentId,
        Guid subOrderId,
        Guid storeId,
        string carrierCode,
        bool isManualFallback);

    [LoggerMessage(
        EventId = 6107,
        Level = LogLevel.Information,
        Message = "Skipped ReturnApproved event {EventId} for SubOrder {SubOrderId}: return Shipment {ShipmentId} already exists.")]
    public static partial void ReturnApprovedSkipped(
        ILogger logger,
        Guid eventId,
        Guid subOrderId,
        Guid shipmentId);

    [LoggerMessage(
        EventId = 6108,
        Level = LogLevel.Information,
        Message = "Recorded warehouse receipt for return Shipment {ShipmentId} (SubOrder {SubOrderId}, Store {StoreId}, Outcome={Outcome}).")]
    public static partial void ReturnReceived(
        ILogger logger,
        Guid shipmentId,
        Guid subOrderId,
        Guid storeId,
        string outcome);
}
