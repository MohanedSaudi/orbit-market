using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Commission;

/// <summary>
/// Payments-owned read copy of a vendor store's active performance tier and subscription plan commission
/// reductions, updated asynchronously by <c>VendorTierChanged</c> and <c>VendorPlanChanged</c>.
/// Tracks independent aggregate versions per source aggregate so out-of-order deliveries are safely ignored.
/// </summary>
internal sealed class VendorCommissionProfile
{
    public const int MaxTierOrPlanLength = 32;
    public const string DefaultTier = "Bronze";
    public const string DefaultPlan = "Basic";

    private VendorCommissionProfile()
    {
        CurrentTier = DefaultTier;
        CurrentPlan = DefaultPlan;
    }

    private VendorCommissionProfile(Guid vendorId, DateTimeOffset now)
    {
        VendorId = vendorId;
        CurrentTier = DefaultTier;
        TierReductionRate = 0m;
        TierSourceAggregateVersion = 0;
        CurrentPlan = DefaultPlan;
        PlanReductionRate = 0m;
        PlanSourceAggregateVersion = 0;
        UpdatedAt = now;
    }

    public Guid VendorId { get; private set; }

    public string CurrentTier { get; private set; }

    public decimal TierReductionRate { get; private set; }

    public long TierSourceAggregateVersion { get; private set; }

    public string CurrentPlan { get; private set; }

    public decimal PlanReductionRate { get; private set; }

    public long PlanSourceAggregateVersion { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Result<VendorCommissionProfile> CreateDefault(Guid vendorId, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        return vendorId == Guid.Empty
            ? Result.Failure<VendorCommissionProfile>(CommissionErrors.InvalidVendorId)
            : Result.Success(new VendorCommissionProfile(vendorId, timeProvider.GetUtcNow()));
    }

    public Result<bool> ApplyTierChange(
        string newTier,
        decimal reductionRate,
        long aggregateVersion,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (string.IsNullOrWhiteSpace(newTier) || newTier.Trim().Length > MaxTierOrPlanLength)
        {
            return CommissionErrors.InvalidTierName;
        }

        if (reductionRate < 0m || reductionRate > 1m)
        {
            return CommissionErrors.InvalidReductionRate;
        }

        if (IsStale(aggregateVersion, TierSourceAggregateVersion))
        {
            return Result.Success(false);
        }

        CurrentTier = newTier.Trim();
        TierReductionRate = reductionRate;
        if (aggregateVersion > TierSourceAggregateVersion)
        {
            TierSourceAggregateVersion = aggregateVersion;
        }

        UpdatedAt = timeProvider.GetUtcNow();
        return Result.Success(true);
    }

    public Result<bool> ApplyPlanChange(
        string newPlan,
        decimal reductionRate,
        long aggregateVersion,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (string.IsNullOrWhiteSpace(newPlan) || newPlan.Trim().Length > MaxTierOrPlanLength)
        {
            return CommissionErrors.InvalidPlanName;
        }

        if (reductionRate < 0m || reductionRate > 1m)
        {
            return CommissionErrors.InvalidReductionRate;
        }

        if (IsStale(aggregateVersion, PlanSourceAggregateVersion))
        {
            return Result.Success(false);
        }

        CurrentPlan = newPlan.Trim();
        PlanReductionRate = reductionRate;
        if (aggregateVersion > PlanSourceAggregateVersion)
        {
            PlanSourceAggregateVersion = aggregateVersion;
        }

        UpdatedAt = timeProvider.GetUtcNow();
        return Result.Success(true);
    }

    private static bool IsStale(long incomingVersion, long currentVersion) =>
        incomingVersion > 0 && currentVersion > 0 && incomingVersion < currentVersion;
}
