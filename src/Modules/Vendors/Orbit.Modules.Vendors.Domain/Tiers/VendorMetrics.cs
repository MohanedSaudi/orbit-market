using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Domain.Stores;
using Orbit.Modules.Vendors.Domain.Tiers.Events;

namespace Orbit.Modules.Vendors.Domain.Tiers;

internal sealed record RollingMetricsSnapshot
{
    private RollingMetricsSnapshot()
    {
    }

    private RollingMetricsSnapshot(DateTimeOffset windowStart, DateTimeOffset windowEnd, int windowDays, int completedOrders, int cancelledOrders, int lateShipments, int faultyReturns, decimal averageRating)
    {
        WindowStart = windowStart;
        WindowEnd = windowEnd;
        WindowDays = windowDays;
        CompletedOrders = completedOrders;
        CancelledOrders = cancelledOrders;
        LateShipments = lateShipments;
        FaultyReturns = faultyReturns;
        AverageRating = averageRating;
    }

    public DateTimeOffset WindowStart { get; private set; }
    public DateTimeOffset WindowEnd { get; private set; }
    public int WindowDays { get; private set; }
    public int CompletedOrders { get; private set; }
    public int CancelledOrders { get; private set; }
    public int LateShipments { get; private set; }
    public int FaultyReturns { get; private set; }
    public decimal AverageRating { get; private set; }

    public decimal CancellationRate => CompletedOrders + CancelledOrders == 0 ? 0m : (decimal)CancelledOrders / (CompletedOrders + CancelledOrders);
    public decimal LateShipmentRate => CompletedOrders == 0 ? (LateShipments > 0 ? 1m : 0m) : (decimal)LateShipments / CompletedOrders;
    public decimal FaultyReturnRate => CompletedOrders == 0 ? (FaultyReturns > 0 ? 1m : 0m) : (decimal)FaultyReturns / CompletedOrders;

    public static Result<RollingMetricsSnapshot> Create(DateTimeOffset windowEnd, int completedOrders, int cancelledOrders, int lateShipments, int faultyReturns, decimal averageRating, int windowDays = TierPolicy.DefaultRollingWindowDays)
    {
        if (windowDays <= 0)
        {
            return TierErrors.InvalidWindow;
        }

        if (completedOrders < 0 || cancelledOrders < 0 || lateShipments < 0 || faultyReturns < 0)
        {
            return TierErrors.InvalidMetrics;
        }

        if (averageRating is < 0m or > 5m)
        {
            return TierErrors.InvalidRating;
        }

        DateTimeOffset utcEnd = windowEnd.ToUniversalTime();
        return Result.Success(new RollingMetricsSnapshot(utcEnd.AddDays(-windowDays), utcEnd, windowDays, completedOrders, cancelledOrders, lateShipments, faultyReturns, averageRating));
    }
}

internal sealed class VendorMetrics : AggregateRoot<StoreId>
{
    private VendorMetrics()
    {
    }

    private VendorMetrics(StoreId storeId, DateTimeOffset createdAt) : base(storeId)
    {
        CurrentTier = VendorTier.Bronze;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    public VendorTier CurrentTier { get; private set; }
    public VendorTier? PendingDowngradeTier { get; private set; }
    public DateTimeOffset? GraceWarningIssuedAt { get; private set; }
    public DateTimeOffset? GraceEndsAt { get; private set; }
    public DateTimeOffset? LastEvaluatedAt { get; private set; }
    public RollingMetricsSnapshot? LatestMetrics { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public bool IsInDowngradeGrace => PendingDowngradeTier.HasValue && GraceEndsAt.HasValue;

    public static Result<VendorMetrics> CreateForStore(StoreId storeId, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        return storeId is null ? TierErrors.StoreRequired : Result.Success(new VendorMetrics(storeId, timeProvider.GetUtcNow()));
    }

    public Result<TierEvaluationOutcome> EvaluateTier(RollingMetricsSnapshot metrics, TierPolicy policy, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        if (metrics is null)
        {
            return TierErrors.MetricsRequired;
        }

        if (policy is null)
        {
            return TierErrors.PolicyRequired;
        }

        if (metrics.WindowDays != policy.RollingWindowDays)
        {
            return TierErrors.WindowMismatch;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        VendorTier previousTier = CurrentTier;
        VendorTier qualifiedTier = policy.DetermineQualifiedTier(metrics);
        LatestMetrics = metrics;
        LastEvaluatedAt = now;
        UpdatedAt = now;

        if (qualifiedTier > CurrentTier)
        {
            ApplyTierChange(qualifiedTier, policy, timeProvider, now);
            return Result.Success(new TierEvaluationOutcome(TierTransitionKind.Upgraded, previousTier, CurrentTier, qualifiedTier, null, false));
        }

        if (qualifiedTier == CurrentTier)
        {
            ClearGrace();
            return Result.Success(new TierEvaluationOutcome(TierTransitionKind.Unchanged, previousTier, CurrentTier, qualifiedTier, null, false));
        }

        if (policy.DowngradeGraceMonths == 0 || (GraceEndsAt.HasValue && now >= GraceEndsAt.Value))
        {
            ApplyTierChange(qualifiedTier, policy, timeProvider, now);
            return Result.Success(new TierEvaluationOutcome(TierTransitionKind.Downgraded, previousTier, CurrentTier, qualifiedTier, null, false));
        }

        PendingDowngradeTier = qualifiedTier;
        if (!GraceEndsAt.HasValue)
        {
            GraceWarningIssuedAt = now;
            GraceEndsAt = now.AddMonths(policy.DowngradeGraceMonths);
        }

        return Result.Success(new TierEvaluationOutcome(TierTransitionKind.DowngradeGraceWarning, previousTier, CurrentTier, qualifiedTier, GraceEndsAt, true));
    }

    private void ApplyTierChange(VendorTier newTier, TierPolicy policy, TimeProvider timeProvider, DateTimeOffset now)
    {
        VendorTier previousTier = CurrentTier;
        CurrentTier = newTier;
        ClearGrace();
        RaiseDomainEvent(new VendorTierChangedDomainEvent(StronglyTypedId.NewGuid(timeProvider), now, Id, previousTier, newTier, policy.GetCommissionReductionRate(newTier)));
    }

    private void ClearGrace()
    {
        PendingDowngradeTier = null;
        GraceWarningIssuedAt = null;
        GraceEndsAt = null;
    }
}
