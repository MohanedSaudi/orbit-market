using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Application.Tiers;

internal enum VendorMetricKind
{
    OrderCompleted = 0,
    LineCancelled = 1,
    ReturnCompleted = 2,
    ItemMarkedDamaged = 3,
    ReviewPublished = 4,
}

internal sealed record VendorMetricEvent(
    Guid EventId,
    StoreId StoreId,
    VendorMetricKind Kind,
    DateTimeOffset OccurredAt,
    Guid? SubOrderId = null,
    int? Rating = null);

internal sealed record RollingMetricCounts(
    int CompletedOrders,
    int CancelledOrders,
    int LateShipments,
    int FaultyReturns,
    decimal AverageRating)
{
    public static readonly RollingMetricCounts Empty = new(0, 0, 0, 0, 0m);
}

internal interface IVendorMetricEventStore
{
    Task<bool> RecordAsync(VendorMetricEvent metricEvent, CancellationToken cancellationToken);

    Task<IReadOnlyList<StoreId>> GetPendingEvaluationStoreIdsAsync(
        DateTimeOffset monthStartUtc,
        int batchSize,
        CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<StoreId, RollingMetricCounts>> GetRollingMetricsAsync(
        IReadOnlyCollection<StoreId> storeIds,
        DateTimeOffset windowStartUtc,
        DateTimeOffset windowEndUtc,
        CancellationToken cancellationToken);
}
