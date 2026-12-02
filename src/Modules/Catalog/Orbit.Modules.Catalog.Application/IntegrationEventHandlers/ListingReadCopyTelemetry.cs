using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.Extensions.Logging;

namespace Orbit.Modules.Catalog.Application.IntegrationEventHandlers;

internal static partial class ListingReadCopyTelemetry
{
    public const string ActivitySourceName = "Orbit.Catalog";
    public const string MeterName = "Orbit.Catalog";

    public static readonly ActivitySource ActivitySource = new(ActivitySourceName);
    public static readonly Meter Meter = new(MeterName);

    public static readonly Counter<long> ListingDetailsQueries = Meter.CreateCounter<long>(
        "orbit.catalog.listing_details_queries",
        unit: "{queries}",
        description: "GetListingDetails query outcomes.");

    public static readonly Counter<long> ReadCopyConsumerEvents = Meter.CreateCounter<long>(
        "orbit.catalog.read_copy_consumer_events",
        unit: "{events}",
        description: "Pricing and Inventory read-copy integration event consumer outcomes.");

    [LoggerMessage(
        EventId = 3201,
        Level = LogLevel.Debug,
        Message = "Loaded listing details for ListingId={ListingId} (Variants={VariantCount}, InStock={InStock})")]
    public static partial void ListingDetailsLoaded(
        ILogger logger,
        Guid listingId,
        int variantCount,
        bool inStock);

    [LoggerMessage(
        EventId = 3202,
        Level = LogLevel.Debug,
        Message = "Listing details not found or unpublished for ListingId={ListingId}")]
    public static partial void ListingDetailsNotFound(ILogger logger, Guid listingId);

    [LoggerMessage(
        EventId = 3203,
        Level = LogLevel.Information,
        Message = "Catalog read-copy event {EventType} processed (EventId={EventId}, SkuId={SkuId}, ProductId={ProductId}, Outcome={Outcome})")]
    public static partial void ReadCopyEventProcessed(
        ILogger logger,
        string eventType,
        Guid eventId,
        Guid skuId,
        Guid? productId,
        string outcome);

    [LoggerMessage(
        EventId = 3204,
        Level = LogLevel.Information,
        Message = "Ignored stale catalog read-copy event {EventType} (EventId={EventId}, SkuId={SkuId}, IncomingVersion={IncomingVersion}, CurrentVersion={CurrentVersion})")]
    public static partial void StaleReadCopyEventIgnored(
        ILogger logger,
        string eventType,
        Guid eventId,
        Guid skuId,
        long incomingVersion,
        long currentVersion);

    [LoggerMessage(
        EventId = 3205,
        Level = LogLevel.Warning,
        Message = "ReservationReleased event {EventId} referenced ReservationId={ReservationId} which was not found in Inventory")]
    public static partial void ReservationNotFoundOnRelease(
        ILogger logger,
        Guid eventId,
        Guid reservationId);
}
