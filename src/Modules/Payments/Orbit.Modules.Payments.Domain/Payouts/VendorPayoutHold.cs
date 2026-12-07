namespace Orbit.Modules.Payments.Domain.Payouts;

/// <summary>
/// Tracks payout and escrow-release holds placed on a vendor store due to <c>VendorSuspended</c>
/// and lifted on <c>VendorReinstated</c>.
/// </summary>
internal sealed class VendorPayoutHold
{
    public const int MaxReasonLength = 500;

    private VendorPayoutHold()
    {
    }

    private VendorPayoutHold(
        Guid vendorId,
        bool isHeld,
        string? reason,
        long sourceAggregateVersion,
        DateTimeOffset? heldAt,
        DateTimeOffset? reinstatedAt,
        DateTimeOffset updatedAt)
    {
        VendorId = vendorId;
        IsHeld = isHeld;
        Reason = reason;
        SourceAggregateVersion = sourceAggregateVersion;
        HeldAt = heldAt;
        ReinstatedAt = reinstatedAt;
        UpdatedAt = updatedAt;
    }

    public Guid VendorId { get; private set; }

    public bool IsHeld { get; private set; }

    public string? Reason { get; private set; }

    public long SourceAggregateVersion { get; private set; }

    public DateTimeOffset? HeldAt { get; private set; }

    public DateTimeOffset? ReinstatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static VendorPayoutHold CreateHeld(
        Guid vendorId,
        string? reason,
        long aggregateVersion,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        DateTimeOffset now = timeProvider.GetUtcNow();
        return new VendorPayoutHold(
            vendorId,
            isHeld: true,
            NormalizeReason(reason),
            Math.Max(0, aggregateVersion),
            heldAt: now,
            reinstatedAt: null,
            updatedAt: now);
    }

    public static VendorPayoutHold CreateReleased(
        Guid vendorId,
        long aggregateVersion,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        DateTimeOffset now = timeProvider.GetUtcNow();
        return new VendorPayoutHold(
            vendorId,
            isHeld: false,
            reason: null,
            Math.Max(0, aggregateVersion),
            heldAt: null,
            reinstatedAt: now,
            updatedAt: now);
    }

    public bool Hold(string? reason, long aggregateVersion, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        if (IsStale(aggregateVersion))
        {
            return false;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        IsHeld = true;
        Reason = NormalizeReason(reason);
        HeldAt = now;
        ReinstatedAt = null;
        if (aggregateVersion > SourceAggregateVersion)
        {
            SourceAggregateVersion = aggregateVersion;
        }

        UpdatedAt = now;
        return true;
    }

    public bool Release(long aggregateVersion, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        if (IsStale(aggregateVersion))
        {
            return false;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        IsHeld = false;
        Reason = null;
        ReinstatedAt = now;
        if (aggregateVersion > SourceAggregateVersion)
        {
            SourceAggregateVersion = aggregateVersion;
        }

        UpdatedAt = now;
        return true;
    }

    private bool IsStale(long incomingVersion) =>
        incomingVersion > 0 && SourceAggregateVersion > 0 && incomingVersion < SourceAggregateVersion;

    private static string NormalizeReason(string? reason)
    {
        string trimmed = string.IsNullOrWhiteSpace(reason) ? "Vendor suspended." : reason.Trim();
        return trimmed.Length <= MaxReasonLength ? trimmed : trimmed[..MaxReasonLength];
    }
}
