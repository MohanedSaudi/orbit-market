using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Application.Orders.ListBuyerOrders;
using Orbit.Modules.Ordering.Application.Orders.ListVendorPickList;

namespace Orbit.Modules.Ordering.Application.Orders;

internal interface IVendorsStoreGateway
{
    Task<Result<bool>> IsStoreMemberAsync(Guid storeId, Guid userId, CancellationToken cancellationToken);
}

internal interface IOrderReadRepository
{
    Task<IReadOnlyList<VendorPickListLine>> ListVendorPickListAsync(
        Guid storeId,
        int limit,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<BuyerOrderSummary>> ListBuyerOrdersAsync(
        Guid buyerId,
        string? statusFilter,
        int limit,
        CancellationToken cancellationToken);

    Task<OrderTimelineRecord?> GetOrderTimelineRecordAsync(
        Guid subOrderId,
        CancellationToken cancellationToken);
}

internal sealed record OrderTimelineRecord(
    Guid SubOrderId,
    Guid OrderGroupId,
    Guid BuyerId,
    Guid StoreId,
    string Status,
    DateTimeOffset PlacedAt,
    DateTimeOffset? ConfirmedAt,
    DateTimeOffset? PackedAt,
    DateTimeOffset? ShippedAt,
    DateTimeOffset? DeliveredAt,
    DateTimeOffset? ReturnWindowClosesAt,
    DateTimeOffset? CompletedAt,
    DateTimeOffset? CancelledAt,
    string? CancellationReason,
    Guid? ShipmentId);

internal sealed record SubOrderTransitionResponse(
    Guid SubOrderId,
    Guid OrderGroupId,
    Guid StoreId,
    string Status,
    DateTimeOffset OccurredAt);

internal static class OrderUseCaseErrors
{
    public const string CannotCancelAfterShipmentErrorCode = "SubOrder.CannotCancelAfterShipment";

    public static readonly Error SubOrderNotFound =
        Error.NotFound("Ordering.SubOrderNotFound", "The specified sub-order was not found.");

    public static readonly Error UnauthorizedStoreAction =
        Error.Forbidden("Ordering.UnauthorizedStoreAction", "Caller is not an active member of the sub-order's store.");

    public static readonly Error OrderAccessDenied =
        Error.Forbidden("Ordering.OrderAccessDenied", "Caller is not authorized to view this order.");

    public static readonly Error OrderCancelDenied =
        Error.Forbidden("Ordering.OrderCancelDenied", "Caller is not authorized to cancel this order.");

    public static readonly Error LineCancelDenied =
        Error.Forbidden("Ordering.LineCancelDenied", "Caller is not authorized to cancel lines on this order.");

    public static readonly Error VendorsGatewayUnavailable =
        Error.Failure("Ordering.VendorsGatewayUnavailable", "Store membership verification is temporarily unavailable.");
}

internal static partial class OrderTelemetry
{
    public const string SourceName = "Orbit.Ordering.Orders";

    public static readonly ActivitySource ActivitySource = new(SourceName);

    private static readonly Meter Meter = new(SourceName);

    public static readonly Counter<long> SubOrderTransitionsCounter = Meter.CreateCounter<long>(
        "orbit.ordering.sub_orders.transitions",
        unit: "{transition}",
        description: "Number of vendor sub-order lifecycle transitions.");

    public static readonly Counter<long> OrderQueriesCounter = Meter.CreateCounter<long>(
        "orbit.ordering.orders.queries",
        unit: "{query}",
        description: "Number of ordering read queries executed.");

    public static readonly Counter<long> ReturnWindowsClosedCounter = Meter.CreateCounter<long>(
        "orbit.ordering.return_windows.closed",
        unit: "{sub_order}",
        description: "Number of sub-order return windows closed.");

    public static readonly Counter<long> UserPiiAnonymizedCounter = Meter.CreateCounter<long>(
        "orbit.ordering.privacy.user_anonymizations",
        unit: "{user}",
        description: "Number of buyer accounts anonymized in Ordering.");

    public static readonly Counter<long> VendorSuspensionEventsCounter = Meter.CreateCounter<long>(
        "orbit.ordering.vendors.suspension_events",
        unit: "{event}",
        description: "Number of VendorSuspended/VendorReinstated events processed in Ordering.");

    public static readonly Counter<long> ChargebackFlagsCounter = Meter.CreateCounter<long>(
        "orbit.ordering.sub_orders.chargeback_flags",
        unit: "{sub_order}",
        description: "Number of sub-orders flagged for review due to ChargebackOpened events.");

    [LoggerMessage(EventId = 5201, Level = LogLevel.Information,
        Message = "SubOrder {SubOrderId} for Store {StoreId} confirmed by actor {ActorUserId}.")]
    public static partial void SubOrderConfirmed(ILogger logger, Guid subOrderId, Guid storeId, Guid actorUserId);

    [LoggerMessage(EventId = 5202, Level = LogLevel.Information,
        Message = "SubOrder {SubOrderId} for Store {StoreId} packed by actor {ActorUserId}.")]
    public static partial void SubOrderPacked(ILogger logger, Guid subOrderId, Guid storeId, Guid actorUserId);

    [LoggerMessage(EventId = 5203, Level = LogLevel.Warning,
        Message = "Store-membership check denied {Operation} for Store {StoreId} and actor {ActorUserId}.")]
    public static partial void StoreMembershipDenied(ILogger logger, string operation, Guid storeId, Guid actorUserId);

    [LoggerMessage(EventId = 5204, Level = LogLevel.Warning,
        Message = "Order timeline access denied for SubOrder {SubOrderId} and actor {ActorUserId}.")]
    public static partial void OrderAccessDenied(ILogger logger, Guid subOrderId, Guid actorUserId);

    [LoggerMessage(EventId = 5205, Level = LogLevel.Information,
        Message = "SubOrder {SubOrderId} (OrderGroup {OrderGroupId}, Store {StoreId}) cancelled by actor {ActorUserId}.")]
    public static partial void SubOrderCancelled(
        ILogger logger,
        Guid subOrderId,
        Guid orderGroupId,
        Guid storeId,
        Guid actorUserId);

    [LoggerMessage(EventId = 5206, Level = LogLevel.Warning,
        Message = "Order cancel denied for SubOrder {SubOrderId} and actor {ActorUserId}.")]
    public static partial void OrderCancelDenied(ILogger logger, Guid subOrderId, Guid actorUserId);

    [LoggerMessage(EventId = 5207, Level = LogLevel.Information,
        Message = "SubOrder {SubOrderId} for Store {StoreId} marked shipped with Shipment {ShipmentId}.")]
    public static partial void SubOrderShipped(ILogger logger, Guid subOrderId, Guid storeId, Guid shipmentId);

    [LoggerMessage(EventId = 5208, Level = LogLevel.Information,
        Message = "SubOrder {SubOrderId} for Store {StoreId} marked delivered; return window closes at {ReturnWindowClosesAt}.")]
    public static partial void SubOrderDelivered(
        ILogger logger,
        Guid subOrderId,
        Guid storeId,
        DateTimeOffset returnWindowClosesAt);

    [LoggerMessage(EventId = 5209, Level = LogLevel.Information,
        Message = "Closed {ClosedCount} elapsed sub-order return windows.")]
    public static partial void ReturnWindowsClosedBatch(ILogger logger, int closedCount);

    [LoggerMessage(EventId = 5210, Level = LogLevel.Information,
        Message = "CloseReturnWindowsJob completed: closed {TotalClosed} sub-orders across {BatchesExecuted} batches.")]
    public static partial void CloseReturnWindowsJobCompleted(ILogger logger, int totalClosed, int batchesExecuted);

    [LoggerMessage(EventId = 5211, Level = LogLevel.Information,
        Message = "Anonymized shipping address PII for buyer {BuyerId} across {OrderGroupCount} order group(s) and {SubOrderCount} sub-order(s).")]
    public static partial void BuyerShippingAddressesAnonymized(
        ILogger logger,
        Guid buyerId,
        int orderGroupCount,
        int subOrderCount);

    [LoggerMessage(EventId = 5212, Level = LogLevel.Warning,
        Message = "Processed VendorSuspended for Store {StoreId} (event {EventId}): flagged {FlaggedSubOrders} unshipped sub-order(s) for review.")]
    public static partial void VendorSuspendedProcessed(
        ILogger logger,
        Guid storeId,
        Guid eventId,
        int flaggedSubOrders);

    [LoggerMessage(EventId = 5213, Level = LogLevel.Information,
        Message = "Processed VendorReinstated for Store {StoreId} (event {EventId}): cleared suspension review hold on {ClearedSubOrders} sub-order(s).")]
    public static partial void VendorReinstatedProcessed(
        ILogger logger,
        Guid storeId,
        Guid eventId,
        int clearedSubOrders);

    [LoggerMessage(EventId = 5214, Level = LogLevel.Information,
        Message = "Ignored stale {EventType} event {EventId} for Store {StoreId} (incoming version {IncomingVersion} < current {CurrentVersion}).")]
    public static partial void StaleVendorEventIgnored(
        ILogger logger,
        string eventType,
        Guid eventId,
        Guid storeId,
        long incomingVersion,
        long currentVersion);

    [LoggerMessage(EventId = 5215, Level = LogLevel.Information,
        Message = "OrderLine {OrderLineId} on SubOrder {SubOrderId} (OrderGroup {OrderGroupId}, Store {StoreId}, SKU {SkuId}) cancelled by actor {ActorUserId}.")]
    public static partial void OrderLineCancelled(
        ILogger logger,
        Guid orderLineId,
        Guid subOrderId,
        Guid orderGroupId,
        Guid storeId,
        Guid skuId,
        Guid actorUserId);

    [LoggerMessage(EventId = 5216, Level = LogLevel.Warning,
        Message = "Order line cancel denied for SubOrder {SubOrderId}, OrderLine {OrderLineId}, and actor {ActorUserId}.")]
    public static partial void LineCancelDenied(
        ILogger logger,
        Guid subOrderId,
        Guid orderLineId,
        Guid actorUserId);

    [LoggerMessage(EventId = 5217, Level = LogLevel.Warning,
        Message = "Flagged SubOrder {SubOrderId} for review due to Chargeback {ChargebackId} ({DisputedAmountMinorUnits} {CurrencyCode}, event {EventId}).")]
    public static partial void SubOrderFlaggedForChargeback(
        ILogger logger,
        Guid subOrderId,
        Guid chargebackId,
        long disputedAmountMinorUnits,
        string currencyCode,
        Guid eventId);

    [LoggerMessage(EventId = 5218, Level = LogLevel.Warning,
        Message = "ChargebackOpened event {EventId} (Chargeback {ChargebackId}) referenced unknown SubOrder {SubOrderId}; ignored idempotently.")]
    public static partial void ChargebackSubOrderMissing(
        ILogger logger,
        Guid subOrderId,
        Guid chargebackId,
        Guid eventId);
}
