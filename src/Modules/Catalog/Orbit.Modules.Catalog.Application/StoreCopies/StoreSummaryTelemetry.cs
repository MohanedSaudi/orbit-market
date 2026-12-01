using System.Diagnostics.Metrics;

using Microsoft.Extensions.Logging;

using Orbit.Modules.Catalog.Application.Categories;

namespace Orbit.Modules.Catalog.Application.StoreCopies;

internal static partial class StoreSummaryTelemetry
{
    public static readonly Counter<long> StoreSummaryUpdates =
        CategoryTelemetry.Meter.CreateCounter<long>(
            "orbit.catalog.store_summaries",
            "{update}",
            "Catalog StoreSummary read-copy updates by outcome.");

    public static readonly Counter<long> VendorConsumerEvents =
        CategoryTelemetry.Meter.CreateCounter<long>(
            "orbit.catalog.vendor_events",
            "{event}",
            "Vendor integration events consumed by Catalog by event type and outcome.");

    [LoggerMessage(
        EventId = 4320,
        Level = LogLevel.Information,
        Message = "StoreSummary '{StoreId}' refreshed (active={IsActive}, version={AggregateVersion}).")]
    public static partial void StoreSummaryRefreshed(
        ILogger logger,
        Guid storeId,
        bool isActive,
        long aggregateVersion);

    [LoggerMessage(
        EventId = 4321,
        Level = LogLevel.Information,
        Message = "StoreSummaryRefreshed domain event processed for store '{StoreId}' (active={IsActive}).")]
    public static partial void StoreSummaryRefreshedEventHandled(
        ILogger logger,
        Guid storeId,
        bool isActive);

    [LoggerMessage(
        EventId = 4322,
        Level = LogLevel.Information,
        Message = "Catalog consumer ignored stale '{EventType}' event '{EventId}' for store '{StoreId}' (incomingVersion={IncomingVersion} < currentVersion={CurrentVersion}).")]
    public static partial void StaleVendorEventIgnored(
        ILogger logger,
        string eventType,
        Guid eventId,
        Guid storeId,
        long incomingVersion,
        long currentVersion);

    [LoggerMessage(
        EventId = 4323,
        Level = LogLevel.Information,
        Message = "Catalog consumer processed '{EventType}' event '{EventId}' for store '{StoreId}' with outcome '{Outcome}'.")]
    public static partial void VendorEventProcessed(
        ILogger logger,
        string eventType,
        Guid eventId,
        Guid storeId,
        string outcome);

    [LoggerMessage(
        EventId = 4324,
        Level = LogLevel.Information,
        Message = "VendorSuspended event '{EventId}' for store '{StoreId}' unpublished {UnpublishedCount} published listings.")]
    public static partial void StoreListingsUnpublishedOnSuspension(
        ILogger logger,
        Guid eventId,
        Guid storeId,
        int unpublishedCount);
}
