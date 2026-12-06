using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.Extensions.Logging;

using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Application.Abstractions;

internal static partial class PaymentsApplicationTelemetry
{
    public const string SourceName = "Orbit.Payments";

    public static readonly ActivitySource ActivitySource = new(SourceName);

    public static readonly Meter Meter = new(SourceName);

    public static readonly Counter<long> PaymentOperations = Meter.CreateCounter<long>(
        "orbit.payments.operations",
        unit: "{operation}",
        description: "Payments application command outcomes by operation.");

    public static readonly Counter<long> WebhookProcessing = Meter.CreateCounter<long>(
        "orbit.payments.webhooks.processed",
        unit: "{webhook}",
        description: "Provider webhook processing outcomes (processed, duplicate, failed).");

    [LoggerMessage(
        EventId = 4601,
        Level = LogLevel.Information,
        Message = "Payment operation completed. Operation={Operation} PaymentIntentId={PaymentIntentId} Status={Status}")]
    public static partial void PaymentOperationCompleted(
        ILogger logger,
        string operation,
        Guid paymentIntentId,
        string status);

    [LoggerMessage(
        EventId = 4602,
        Level = LogLevel.Information,
        Message = "Processed provider webhook. Provider={Provider} EventType={EventType} PaymentIntentId={PaymentIntentId} Outcome={Outcome}")]
    public static partial void WebhookProcessed(
        ILogger logger,
        string provider,
        string eventType,
        Guid paymentIntentId,
        string outcome);

    [LoggerMessage(
        EventId = 4603,
        Level = LogLevel.Warning,
        Message = "Provider webhook processing failed. Provider={Provider} EventType={EventType} PaymentIntentId={PaymentIntentId} ErrorCode={ErrorCode}")]
    public static partial void WebhookProcessingFailed(
        ILogger logger,
        string provider,
        string eventType,
        Guid paymentIntentId,
        string errorCode);

    [LoggerMessage(
        EventId = 4604,
        Level = LogLevel.Information,
        Message = "Processed OrderCancelled for SubOrder={SubOrderId} PaymentIntentId={PaymentIntentId} Action={Action} Status={Status}")]
    public static partial void OrderCancelledProcessed(
        ILogger logger,
        Guid subOrderId,
        Guid paymentIntentId,
        string action,
        PaymentStatus status);

    [LoggerMessage(
        EventId = 4605,
        Level = LogLevel.Warning,
        Message = "Deferred auth void for partial multi-vendor OrderCancelled. SubOrder={SubOrderId} PaymentIntentId={PaymentIntentId} CancelledMinorUnits={CancelledMinorUnits} TotalIntentMinorUnits={TotalIntentMinorUnits}")]
    public static partial void OrderCancelledDeferred(
        ILogger logger,
        Guid subOrderId,
        Guid paymentIntentId,
        long cancelledMinorUnits,
        long totalIntentMinorUnits);

    [LoggerMessage(
        EventId = 4606,
        Level = LogLevel.Information,
        Message = "Captured payment on ShipmentCreated. ShipmentId={ShipmentId} SubOrderId={SubOrderId} PaymentIntentId={PaymentIntentId} AmountMinorUnits={AmountMinorUnits} Status={Status}")]
    public static partial void ShipmentCaptureCompleted(
        ILogger logger,
        Guid shipmentId,
        Guid subOrderId,
        Guid paymentIntentId,
        long amountMinorUnits,
        PaymentStatus status);

    [LoggerMessage(
        EventId = 4607,
        Level = LogLevel.Information,
        Message = "Skipped capture on ShipmentCreated. ShipmentId={ShipmentId} SubOrderId={SubOrderId} PaymentIntentId={PaymentIntentId} Reason={Reason}")]
    public static partial void ShipmentCaptureSkipped(
        ILogger logger,
        Guid shipmentId,
        Guid subOrderId,
        Guid paymentIntentId,
        string reason);

    [LoggerMessage(
        EventId = 4608,
        Level = LogLevel.Information,
        Message = "Posted commission charge. SubOrderId={SubOrderId} VendorId={VendorId} JournalEntryId={JournalEntryId} CommissionMinorUnits={CommissionMinorUnits} Currency={CurrencyCode}")]
    public static partial void CommissionCharged(
        ILogger logger,
        Guid subOrderId,
        Guid vendorId,
        Guid journalEntryId,
        long commissionMinorUnits,
        string currencyCode);

    [LoggerMessage(
        EventId = 4609,
        Level = LogLevel.Information,
        Message = "Posted escrow release. SubOrderId={SubOrderId} VendorId={VendorId} JournalEntryId={JournalEntryId} ReleaseMinorUnits={ReleaseMinorUnits} Currency={CurrencyCode}")]
    public static partial void EscrowReleased(
        ILogger logger,
        Guid subOrderId,
        Guid vendorId,
        Guid journalEntryId,
        long releaseMinorUnits,
        string currencyCode);

    [LoggerMessage(
        EventId = 4610,
        Level = LogLevel.Information,
        Message = "Settled closed return window. SubOrderId={SubOrderId} VendorId={VendorId} CommissionMinorUnits={CommissionMinorUnits} VendorNetMinorUnits={VendorNetMinorUnits} Currency={CurrencyCode}")]
    public static partial void ReturnWindowSettlementCompleted(
        ILogger logger,
        Guid subOrderId,
        Guid vendorId,
        long commissionMinorUnits,
        long vendorNetMinorUnits,
        string currencyCode);
}
