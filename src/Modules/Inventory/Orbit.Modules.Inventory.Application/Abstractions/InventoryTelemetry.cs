using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.Extensions.Logging;

namespace Orbit.Modules.Inventory.Application.Abstractions;

internal static partial class InventoryTelemetry
{
    public const string ActivitySourceName = "Orbit.Modules.Inventory";
    public const string MeterName = "Orbit.Modules.Inventory";

    public static readonly ActivitySource ActivitySource = new(ActivitySourceName);
    private static readonly Meter Meter = new(MeterName);

    public static readonly Counter<long> ReservationAttempts =
        Meter.CreateCounter<long>("inventory.reservations.attempts", description: "Stock reservation attempts by outcome.");

    public static readonly Counter<long> ReservationsCommitted =
        Meter.CreateCounter<long>("inventory.reservations.committed", description: "Reservations committed.");

    public static readonly Counter<long> ReservationsReleased =
        Meter.CreateCounter<long>("inventory.reservations.released", description: "Reservations released.");

    public static readonly Counter<long> ReservationsExpired =
        Meter.CreateCounter<long>("inventory.reservations.expired", description: "Reservations expired by TTL job.");

    public static readonly Counter<long> StockLowAlerts =
        Meter.CreateCounter<long>("inventory.stock.low_alerts", description: "StockLow threshold-crossing alerts enqueued.");

    public static readonly Counter<long> StockAdjustments =
        Meter.CreateCounter<long>("inventory.stock.adjustments", description: "Manual or system stock adjustments.");

    public static readonly Counter<long> CatalogEventsProcessed =
        Meter.CreateCounter<long>("inventory.catalog_events.processed", description: "Catalog events processed by Inventory.");

    public static readonly Counter<long> VendorEventsProcessed =
        Meter.CreateCounter<long>("inventory.vendor_events.processed", description: "Vendor lifecycle events processed by Inventory.");

    public static readonly Counter<long> OrderEventsProcessed =
        Meter.CreateCounter<long>("inventory.order_events.processed", description: "Ordering events processed by Inventory.");

    public static readonly Counter<long> FlashSalesConfigured =
        Meter.CreateCounter<long>("inventory.flash_sales.configured", description: "Flash-sale sharded stock bucket rules configured.");

    public static readonly Counter<long> FlashSaleBucketReservations =
        Meter.CreateCounter<long>("inventory.flash_sales.bucket_reservations", description: "Flash-sale reservations served from sharded buckets.");

    public static readonly Counter<long> FlashSalePurchaseLimitRejections =
        Meter.CreateCounter<long>("inventory.flash_sales.purchase_limit_rejections", description: "Flash-sale reservation attempts rejected for exceeding per-buyer limit.");

    public static readonly Counter<long> ReturnInspections =
        Meter.CreateCounter<long>("inventory.returns.inspections", description: "Returned item inspections by condition outcome.");

    public static readonly Counter<long> DamagedStockUnits =
        Meter.CreateCounter<long>("inventory.returns.damaged_units", description: "Returned units written off to damaged stock bucket.");

    [LoggerMessage(
        EventId = 6101,
        Level = LogLevel.Information,
        Message = "Reserved stock for order group {OrderGroupId}: reservation {ReservationId} with {LineCount} SKU(s), expires {ExpiresAt}.")]
    public static partial void StockReserved(
        ILogger logger,
        Guid orderGroupId,
        Guid reservationId,
        int lineCount,
        DateTimeOffset expiresAt);

    [LoggerMessage(
        EventId = 6102,
        Level = LogLevel.Warning,
        Message = "Stock reservation failed for order group {OrderGroupId} on SKU {SkuId}: {ErrorCode} (requested {Requested}, available {Available}).")]
    public static partial void StockReservationFailed(
        ILogger logger,
        Guid orderGroupId,
        Guid skuId,
        string errorCode,
        int requested,
        int available);

    [LoggerMessage(
        EventId = 6103,
        Level = LogLevel.Information,
        Message = "Committed reservation {ReservationId} for order group {OrderGroupId} ({LineCount} SKU(s)).")]
    public static partial void ReservationCommitted(
        ILogger logger,
        Guid reservationId,
        Guid orderGroupId,
        int lineCount);

    [LoggerMessage(
        EventId = 6104,
        Level = LogLevel.Information,
        Message = "Released reservation {ReservationId} for order group {OrderGroupId} ({LineCount} SKU(s)): {Reason}.")]
    public static partial void ReservationReleased(
        ILogger logger,
        Guid reservationId,
        Guid orderGroupId,
        int lineCount,
        string reason);

    [LoggerMessage(
        EventId = 6105,
        Level = LogLevel.Information,
        Message = "Adjusted stock item {StockItemId} (SKU {SkuId}) by {Delta} ({Reason}); on-hand={OnHand}, available={Available}.")]
    public static partial void StockAdjusted(
        ILogger logger,
        Guid stockItemId,
        Guid skuId,
        int delta,
        string reason,
        int onHand,
        int available);

    [LoggerMessage(
        EventId = 6106,
        Level = LogLevel.Information,
        Message = "Processed ProductPublished event {EventId} for product {ProductId} (store {StoreId}): created {CreatedCount}, reactivated {ReactivatedCount} SKU(s).")]
    public static partial void ProductPublishedProcessed(
        ILogger logger,
        Guid eventId,
        Guid productId,
        Guid storeId,
        int createdCount,
        int reactivatedCount);

    [LoggerMessage(
        EventId = 6107,
        Level = LogLevel.Warning,
        Message = "Atomic stock {Operation} affected 0 rows for stock item {StockItemId} (SKU {SkuId}, quantity {Quantity}).")]
    public static partial void AtomicStockTransitionRejected(
        ILogger logger,
        string operation,
        Guid stockItemId,
        Guid skuId,
        int quantity);

    [LoggerMessage(
        EventId = 6108,
        Level = LogLevel.Information,
        Message = "Expired {ExpiredCount} reservation(s) in batch and released {UnitsReleased} unit(s) back to available stock.")]
    public static partial void ReservationsExpiredBatch(
        ILogger logger,
        int expiredCount,
        int unitsReleased);

    [LoggerMessage(
        EventId = 6109,
        Level = LogLevel.Information,
        Message = "ExpireReservationsJob completed: expired {TotalExpired} reservation(s), released {TotalUnitsReleased} unit(s) across {BatchesExecuted} batch(es).")]
    public static partial void ExpireReservationsJobCompleted(
        ILogger logger,
        int totalExpired,
        int totalUnitsReleased,
        int batchesExecuted);

    [LoggerMessage(
        EventId = 6110,
        Level = LogLevel.Warning,
        Message = "StockLow alert enqueued for stock item {StockItemId} (store {StoreId}, SKU {SkuId}): available={Available}, threshold={Threshold}.")]
    public static partial void StockLowAlertRaised(
        ILogger logger,
        Guid stockItemId,
        Guid storeId,
        Guid skuId,
        int available,
        int threshold);

    [LoggerMessage(
        EventId = 6111,
        Level = LogLevel.Information,
        Message = "Processed OrderCancelled for SubOrder {SubOrderId} (OrderGroup {OrderGroupId}, Store {StoreId}): {Action} across {LineCount} line(s).")]
    public static partial void OrderCancelledProcessed(
        ILogger logger,
        Guid subOrderId,
        Guid orderGroupId,
        Guid storeId,
        string action,
        int lineCount);

    [LoggerMessage(
        EventId = 6112,
        Level = LogLevel.Information,
        Message = "Processed ProductUnpublished event {EventId} for product {ProductId} (store {StoreId}): deactivated {DeactivatedCount} stock item(s).")]
    public static partial void ProductUnpublishedProcessed(
        ILogger logger,
        Guid eventId,
        Guid productId,
        Guid storeId,
        int deactivatedCount);

    [LoggerMessage(
        EventId = 6113,
        Level = LogLevel.Warning,
        Message = "Processed VendorSuspended event {EventId} for store {StoreId}: deactivated {DeactivatedWarehouses} warehouse(s).")]
    public static partial void VendorSuspendedProcessed(
        ILogger logger,
        Guid eventId,
        Guid storeId,
        int deactivatedWarehouses);

    [LoggerMessage(
        EventId = 6114,
        Level = LogLevel.Information,
        Message = "Processed VendorReinstated event {EventId} for store {StoreId}: reactivated {ReactivatedWarehouses} warehouse(s).")]
    public static partial void VendorReinstatedProcessed(
        ILogger logger,
        Guid eventId,
        Guid storeId,
        int reactivatedWarehouses);

    [LoggerMessage(
        EventId = 6115,
        Level = LogLevel.Information,
        Message = "Configured flash sale {FlashSaleRuleId} for store {StoreId}, SKU {SkuId}: allocated {TotalAllocated} unit(s) across {BucketCount} bucket(s), limit {MaxPerBuyer}/buyer ({StartsAt}..{EndsAt}).")]
    public static partial void FlashSaleConfigured(
        ILogger logger,
        Guid flashSaleRuleId,
        Guid storeId,
        Guid skuId,
        int totalAllocated,
        int bucketCount,
        int maxPerBuyer,
        DateTimeOffset startsAt,
        DateTimeOffset endsAt);

    [LoggerMessage(
        EventId = 6116,
        Level = LogLevel.Information,
        Message = "Handled FlashSaleConfiguredDomainEvent for rule {FlashSaleRuleId} (SKU {SkuId}): {BucketCount} bucket(s), limit {MaxPerBuyer}/buyer.")]
    public static partial void FlashSaleConfiguredDomainEventHandled(
        ILogger logger,
        Guid flashSaleRuleId,
        Guid skuId,
        int bucketCount,
        int maxPerBuyer);

    [LoggerMessage(
        EventId = 6117,
        Level = LogLevel.Warning,
        Message = "Rejected flash-sale reservation for rule {FlashSaleRuleId} (SKU {SkuId}) buyer {BuyerId}: requested {Requested} exceeds limit {MaxPerBuyer}/buyer.")]
    public static partial void FlashSalePurchaseLimitRejected(
        ILogger logger,
        Guid flashSaleRuleId,
        Guid skuId,
        Guid buyerId,
        int requested,
        int maxPerBuyer);

    [LoggerMessage(
        EventId = 6118,
        Level = LogLevel.Information,
        Message = "Processed LineCancelled for SubOrder {SubOrderId}, OrderLine {OrderLineId} (OrderGroup {OrderGroupId}, SKU {SkuId}): {Action} ({Quantity} unit(s)).")]
    public static partial void LineCancelledProcessed(
        ILogger logger,
        Guid subOrderId,
        Guid orderLineId,
        Guid orderGroupId,
        Guid skuId,
        string action,
        int quantity);

    [LoggerMessage(
        EventId = 6119,
        Level = LogLevel.Information,
        Message = "Recorded ReturnReceived event {EventId} for Shipment {ShipmentId}, SubOrder {SubOrderId} (Store {StoreId}): pending inspection {InspectionResultId}.")]
    public static partial void ReturnReceivedRecorded(
        ILogger logger,
        Guid eventId,
        Guid shipmentId,
        Guid subOrderId,
        Guid storeId,
        Guid inspectionResultId);

    [LoggerMessage(
        EventId = 6120,
        Level = LogLevel.Information,
        Message = "Restocked returned item for SubOrder {SubOrderId} (Inspection {InspectionResultId}, StockItem {StockItemId}, SKU {SkuId}): +{Quantity} unit(s), on-hand={OnHand}, available={Available}.")]
    public static partial void ReturnedItemRestocked(
        ILogger logger,
        Guid subOrderId,
        Guid inspectionResultId,
        Guid stockItemId,
        Guid skuId,
        int quantity,
        int onHand,
        int available);

    [LoggerMessage(
        EventId = 6121,
        Level = LogLevel.Warning,
        Message = "Marked returned item damaged for SubOrder {SubOrderId} (Inspection {InspectionResultId}, DamagedEntry {DamagedStockEntryId}, StockItem {StockItemId}, SKU {SkuId}): {Quantity} unit(s) moved to damaged bucket.")]
    public static partial void ReturnedItemMarkedDamaged(
        ILogger logger,
        Guid subOrderId,
        Guid inspectionResultId,
        Guid damagedStockEntryId,
        Guid stockItemId,
        Guid skuId,
        int quantity);
}
