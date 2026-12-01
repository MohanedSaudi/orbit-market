using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.Extensions.Logging;

namespace Orbit.Modules.Pricing.Application.Abstractions;

internal static partial class PricingTelemetry
{
    public const string ActivitySourceName = "Orbit.Modules.Pricing";
    public const string MeterName = "Orbit.Modules.Pricing";

    public static readonly ActivitySource ActivitySource = new(ActivitySourceName);
    private static readonly Meter Meter = new(MeterName);

    public static readonly Counter<long> PricesUpdated =
        Meter.CreateCounter<long>("pricing.prices.updated", description: "SKU prices updated by vendors or admins.");

    public static readonly Counter<long> CartsPriced =
        Meter.CreateCounter<long>("pricing.carts.priced", description: "Cart pricing attempts by outcome.");

    public static readonly Counter<long> CatalogEventsProcessed =
        Meter.CreateCounter<long>("pricing.catalog_events.processed", description: "Catalog events processed by Pricing.");

    [LoggerMessage(
        EventId = 6201,
        Level = LogLevel.Information,
        Message = "Processed ProductPublished event {EventId} for product {ProductId} (store {StoreId}): ensured {EntryCount} default price entry(ies).")]
    public static partial void ProductPublishedProcessed(
        ILogger logger,
        Guid eventId,
        Guid productId,
        Guid storeId,
        int entryCount);

    [LoggerMessage(
        EventId = 6202,
        Level = LogLevel.Information,
        Message = "Updated EGP price for SKU {SkuId} in store {StoreId} to {NewPriceMinorUnits} minor units.")]
    public static partial void PriceUpdated(
        ILogger logger,
        Guid skuId,
        Guid storeId,
        long newPriceMinorUnits);

    [LoggerMessage(
        EventId = 6203,
        Level = LogLevel.Information,
        Message = "Priced cart snapshot {SnapshotId} with {LineCount} line(s): net={TotalNetMinorUnits}, vat={TotalTaxMinorUnits}, shipping={TotalShippingMinorUnits}, grand={GrandTotalMinorUnits} EGP minor units.")]
    public static partial void CartPriced(
        ILogger logger,
        Guid snapshotId,
        int lineCount,
        long totalNetMinorUnits,
        long totalTaxMinorUnits,
        long totalShippingMinorUnits,
        long grandTotalMinorUnits);

    [LoggerMessage(
        EventId = 6204,
        Level = LogLevel.Warning,
        Message = "Cart pricing failed with {ErrorCode}: {ErrorDescription}.")]
    public static partial void CartPricingFailed(
        ILogger logger,
        string errorCode,
        string errorDescription);
}
