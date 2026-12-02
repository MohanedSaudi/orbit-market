using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.Extensions.Logging;

namespace Orbit.Modules.Ordering.Application.Carts;

internal static partial class CartTelemetry
{
    public const string SourceName = "Orbit.Modules.Ordering";

    public static readonly ActivitySource ActivitySource = new(SourceName);

    public static readonly Meter Meter = new(SourceName);

    public static readonly Counter<long> CartItemsAdded =
        Meter.CreateCounter<long>("orbit.ordering.cart.items_added", description: "Number of cart item additions.");

    public static readonly Counter<long> CartsMerged =
        Meter.CreateCounter<long>("orbit.ordering.cart.merged", description: "Number of guest-to-buyer cart merges.");

    public static readonly Counter<long> CartsExpired =
        Meter.CreateCounter<long>("orbit.ordering.cart.expired", description: "Number of stale carts expired.");

    [LoggerMessage(
        EventId = 6101,
        Level = LogLevel.Information,
        Message = "Added SKU {SkuId} (qty {Quantity}) to cart {CartId} (guest={IsGuest}).")]
    public static partial void CartItemAdded(ILogger logger, Guid cartId, Guid skuId, int quantity, bool isGuest);

    [LoggerMessage(
        EventId = 6102,
        Level = LogLevel.Information,
        Message = "Merged guest cart {SourceCartId} into buyer cart {TargetCartId} ({ItemCount} total items).")]
    public static partial void CartMerged(ILogger logger, Guid sourceCartId, Guid targetCartId, int itemCount);

    [LoggerMessage(
        EventId = 6103,
        Level = LogLevel.Information,
        Message = "Expired {ExpiredCount} stale ordering carts.")]
    public static partial void CartsExpiredBatch(ILogger logger, int expiredCount);

    [LoggerMessage(
        EventId = 6104,
        Level = LogLevel.Information,
        Message = "ExpireCartsJob completed: expired {TotalExpired} carts across {BatchesExecuted} batches.")]
    public static partial void ExpireCartsJobCompleted(ILogger logger, int totalExpired, int batchesExecuted);
}
