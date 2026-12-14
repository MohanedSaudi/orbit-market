using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Vendors.Domain.Tiers;

internal enum TierTransitionKind
{
    Unchanged = 0,
    Upgraded = 1,
    DowngradeGraceWarning = 2,
    Downgraded = 3,
}

internal sealed record TierEvaluationOutcome(
    TierTransitionKind Kind,
    VendorTier PreviousTier,
    VendorTier EffectiveTier,
    VendorTier QualifiedTier,
    DateTimeOffset? GraceEndsAt,
    bool WarningIssued);

internal sealed record TierCriteria
{
    private TierCriteria(int minCompletedOrders, decimal minAverageRating, decimal maxCancellationRate, decimal maxLateShipmentRate, decimal maxFaultyReturnRate, decimal commissionReductionRate)
    {
        MinCompletedOrders = minCompletedOrders;
        MinAverageRating = minAverageRating;
        MaxCancellationRate = maxCancellationRate;
        MaxLateShipmentRate = maxLateShipmentRate;
        MaxFaultyReturnRate = maxFaultyReturnRate;
        CommissionReductionRate = commissionReductionRate;
    }

    public int MinCompletedOrders { get; }
    public decimal MinAverageRating { get; }
    public decimal MaxCancellationRate { get; }
    public decimal MaxLateShipmentRate { get; }
    public decimal MaxFaultyReturnRate { get; }
    public decimal CommissionReductionRate { get; }

    public static Result<TierCriteria> Create(int minCompletedOrders, decimal minAverageRating, decimal maxCancellationRate, decimal maxLateShipmentRate, decimal maxFaultyReturnRate, decimal commissionReductionRate)
    {
        bool valid = minCompletedOrders >= 0 && minAverageRating is >= 0m and <= 5m &&
            maxCancellationRate is >= 0m and <= 1m && maxLateShipmentRate is >= 0m and <= 1m &&
            maxFaultyReturnRate is >= 0m and <= 1m && commissionReductionRate is >= 0m and < 1m;
        return valid
            ? Result.Success(new TierCriteria(minCompletedOrders, minAverageRating, maxCancellationRate, maxLateShipmentRate, maxFaultyReturnRate, commissionReductionRate))
            : TierErrors.InvalidPolicy;
    }

    public bool IsSatisfiedBy(RollingMetricsSnapshot metrics) =>
        metrics.CompletedOrders >= MinCompletedOrders &&
        metrics.AverageRating >= MinAverageRating &&
        metrics.CancellationRate <= MaxCancellationRate &&
        metrics.LateShipmentRate <= MaxLateShipmentRate &&
        metrics.FaultyReturnRate <= MaxFaultyReturnRate;
}

internal sealed record TierPolicy
{
    public const int DefaultRollingWindowDays = 90;
    public const int DefaultDowngradeGraceMonths = 1;

    public static readonly TierPolicy Default = Create(
        TierCriteria.Create(100, 4.3m, 0.03m, 0.05m, 0.04m, 0.01m).Value,
        TierCriteria.Create(500, 4.6m, 0.015m, 0.02m, 0.02m, 0.02m).Value).Value;

    private TierPolicy(TierCriteria silver, TierCriteria gold, int rollingWindowDays, int downgradeGraceMonths)
    {
        Silver = silver;
        Gold = gold;
        RollingWindowDays = rollingWindowDays;
        DowngradeGraceMonths = downgradeGraceMonths;
    }

    public TierCriteria Silver { get; }
    public TierCriteria Gold { get; }
    public int RollingWindowDays { get; }
    public int DowngradeGraceMonths { get; }

    public static Result<TierPolicy> Create(TierCriteria silver, TierCriteria gold, int rollingWindowDays = DefaultRollingWindowDays, int downgradeGraceMonths = DefaultDowngradeGraceMonths)
    {
        if (silver is null || gold is null || rollingWindowDays <= 0 || downgradeGraceMonths < 0)
        {
            return TierErrors.InvalidPolicy;
        }

        bool goldStricter = gold.MinCompletedOrders >= silver.MinCompletedOrders &&
            gold.MinAverageRating >= silver.MinAverageRating &&
            gold.MaxCancellationRate <= silver.MaxCancellationRate &&
            gold.MaxLateShipmentRate <= silver.MaxLateShipmentRate &&
            gold.MaxFaultyReturnRate <= silver.MaxFaultyReturnRate &&
            gold.CommissionReductionRate >= silver.CommissionReductionRate;
        return goldStricter ? Result.Success(new TierPolicy(silver, gold, rollingWindowDays, downgradeGraceMonths)) : TierErrors.InvalidPolicy;
    }

    public VendorTier DetermineQualifiedTier(RollingMetricsSnapshot metrics)
    {
        ArgumentNullException.ThrowIfNull(metrics);
        if (Gold.IsSatisfiedBy(metrics))
        {
            return VendorTier.Gold;
        }

        return Silver.IsSatisfiedBy(metrics) ? VendorTier.Silver : VendorTier.Bronze;
    }

    public decimal GetCommissionReductionRate(VendorTier tier) => tier switch
    {
        VendorTier.Gold => Gold.CommissionReductionRate,
        VendorTier.Silver => Silver.CommissionReductionRate,
        _ => 0m,
    };
}
