using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.Extensions.Logging;

namespace Orbit.Modules.Ordering.Application.Checkout;

internal static partial class CheckoutTelemetry
{
    public const string SourceName = "Orbit.Ordering.Checkout";

    public static readonly ActivitySource ActivitySource = new(SourceName);

    private static readonly Meter Meter = new(SourceName);

    public static readonly Counter<long> CheckoutStartedCounter = Meter.CreateCounter<long>(
        "orbit.ordering.checkout.started",
        unit: "{checkout}",
        description: "Number of checkout sagas started.");

    public static readonly Counter<long> CheckoutCompletedCounter = Meter.CreateCounter<long>(
        "orbit.ordering.checkout.completed",
        unit: "{checkout}",
        description: "Number of checkout sagas completed with sub-orders placed.");

    public static readonly Counter<long> CheckoutCompensatedCounter = Meter.CreateCounter<long>(
        "orbit.ordering.checkout.compensated",
        unit: "{checkout}",
        description: "Number of checkout sagas compensated after payment failure or expiry.");

    public static readonly Counter<long> LateAuthVoidedCounter = Meter.CreateCounter<long>(
        "orbit.ordering.checkout.late_auth_voided",
        unit: "{payment}",
        description: "Number of late payment authorizations auto-voided after checkout expiry.");

    [LoggerMessage(EventId = 5101, Level = LogLevel.Information,
        Message = "Checkout started for OrderGroup {OrderGroupId} with PaymentIntent {PaymentIntentId} and {VendorCount} vendor(s).")]
    public static partial void CheckoutStarted(
        ILogger logger,
        Guid orderGroupId,
        Guid paymentIntentId,
        int vendorCount);

    [LoggerMessage(EventId = 5102, Level = LogLevel.Warning,
        Message = "Checkout rejected before start: buyer {BuyerId} email is not verified.")]
    public static partial void EmailNotVerified(ILogger logger, Guid buyerId);

    [LoggerMessage(EventId = 5103, Level = LogLevel.Warning,
        Message = "Payment initiation failed for OrderGroup {OrderGroupId}; releasing reservation {ReservationId}.")]
    public static partial void CompensatingFailedPaymentInit(
        ILogger logger,
        Guid orderGroupId,
        Guid reservationId);

    [LoggerMessage(EventId = 5104, Level = LogLevel.Error,
        Message = "Failed to release reservation {ReservationId} during synchronous checkout rollback for OrderGroup {OrderGroupId}.")]
    public static partial void SyncCompensationReleaseFailed(
        ILogger logger,
        Guid orderGroupId,
        Guid reservationId,
        Exception? exception);

    [LoggerMessage(EventId = 5105, Level = LogLevel.Information,
        Message = "Checkout completed for OrderGroup {OrderGroupId}: created {SubOrderCount} SubOrder(s).")]
    public static partial void CheckoutCompleted(ILogger logger, Guid orderGroupId, int subOrderCount);

    [LoggerMessage(EventId = 5106, Level = LogLevel.Information,
        Message = "Checkout compensated for OrderGroup {OrderGroupId} (expired={IsExpired}, reason={Reason}).")]
    public static partial void CheckoutCompensated(ILogger logger, Guid orderGroupId, bool isExpired, string reason);

    [LoggerMessage(EventId = 5107, Level = LogLevel.Warning,
        Message = "Auto-voided late payment authorization for OrderGroup {OrderGroupId}, PaymentIntent {PaymentIntentId}.")]
    public static partial void LateAuthorizationVoided(ILogger logger, Guid orderGroupId, Guid paymentIntentId);

    [LoggerMessage(EventId = 5108, Level = LogLevel.Error,
        Message = "Failed to revert {TargetKind} during synchronous checkout rollback for OrderGroup {OrderGroupId}.")]
    public static partial void SyncCompensationPricingRevertFailed(
        ILogger logger,
        Guid orderGroupId,
        string targetKind,
        Exception? exception);
}
