using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Commission;

/// <summary>
/// Platform-wide commission guardrails: global floor (3% default), fallback category base rate (10% default),
/// and default minimum fee per item.
/// </summary>
internal sealed record CommissionPolicy
{
    public const decimal DefaultGlobalFloorRate = 0.03m;
    public const decimal DefaultFallbackBaseRate = 0.10m;

    private CommissionPolicy(decimal globalFloorRate, decimal defaultBaseRate, Money defaultMinItemFee)
    {
        GlobalFloorRate = globalFloorRate;
        DefaultBaseRate = defaultBaseRate;
        DefaultMinItemFee = defaultMinItemFee;
    }

    public static CommissionPolicy Default { get; } = new(
        DefaultGlobalFloorRate,
        DefaultFallbackBaseRate,
        Money.Zero(Currency.Egp));

    public decimal GlobalFloorRate { get; }

    public decimal DefaultBaseRate { get; }

    public Money DefaultMinItemFee { get; }

    public static Result<CommissionPolicy> Create(
        decimal globalFloorRate,
        decimal defaultBaseRate,
        Money defaultMinItemFee)
    {
        ArgumentNullException.ThrowIfNull(defaultMinItemFee);

        if (globalFloorRate < 0m || globalFloorRate > 1m)
        {
            return CommissionErrors.InvalidFloorRate;
        }

        if (defaultBaseRate < 0m || defaultBaseRate > 1m)
        {
            return CommissionErrors.InvalidBaseRate;
        }

        if (defaultMinItemFee.MinorUnits < 0)
        {
            return CommissionErrors.InvalidMinItemFee;
        }

        return Result.Success(new CommissionPolicy(globalFloorRate, defaultBaseRate, defaultMinItemFee));
    }
}
