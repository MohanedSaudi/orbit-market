namespace Orbit.Modules.Ordering.Domain.Checkout;

/// <summary>
/// Ordering-local read copy of vendor store suspension state updated by <c>VendorSuspended</c>
/// and <c>VendorReinstated</c> integration events so new checkouts are blocked without cross-schema queries.
/// </summary>
internal sealed class VendorStoreStatus
{
    public const int MaxReasonLength = 500;

    private VendorStoreStatus()
    {
    }

    private VendorStoreStatus(
        Guid storeId,
        bool isSuspended,
        string? suspensionReason,
        long sourceAggregateVersion,
        DateTimeOffset updatedAt)
    {
        StoreId = storeId;
        IsSuspended = isSuspended;
        SuspensionReason = suspensionReason;
        SourceAggregateVersion = sourceAggregateVersion;
        UpdatedAt = updatedAt;
    }

    public Guid StoreId { get; private set; }

    public bool IsSuspended { get; private set; }

    public string? SuspensionReason { get; private set; }

    public long SourceAggregateVersion { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static VendorStoreStatus CreateSuspended(
        Guid storeId,
        string? reason,
        long aggregateVersion,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        return new VendorStoreStatus(
            storeId,
            isSuspended: true,
            NormalizeReason(reason),
            Math.Max(0, aggregateVersion),
            timeProvider.GetUtcNow());
    }

    public static VendorStoreStatus CreateActive(
        Guid storeId,
        long aggregateVersion,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        return new VendorStoreStatus(
            storeId,
            isSuspended: false,
            suspensionReason: null,
            Math.Max(0, aggregateVersion),
            timeProvider.GetUtcNow());
    }

    public bool Suspend(string? reason, long aggregateVersion, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        if (IsStale(aggregateVersion))
        {
            return false;
        }

        IsSuspended = true;
        SuspensionReason = NormalizeReason(reason);
        if (aggregateVersion > SourceAggregateVersion)
        {
            SourceAggregateVersion = aggregateVersion;
        }

        UpdatedAt = timeProvider.GetUtcNow();
        return true;
    }

    public bool Reinstate(long aggregateVersion, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        if (IsStale(aggregateVersion))
        {
            return false;
        }

        IsSuspended = false;
        SuspensionReason = null;
        if (aggregateVersion > SourceAggregateVersion)
        {
            SourceAggregateVersion = aggregateVersion;
        }

        UpdatedAt = timeProvider.GetUtcNow();
        return true;
    }

    private bool IsStale(long incomingVersion) =>
        incomingVersion > 0 && SourceAggregateVersion > 0 && incomingVersion < SourceAggregateVersion;

    private static string NormalizeReason(string? reason)
    {
        string trimmed = string.IsNullOrWhiteSpace(reason) ? "Vendor store suspended." : reason.Trim();
        return trimmed.Length <= MaxReasonLength ? trimmed : trimmed[..MaxReasonLength];
    }
}
