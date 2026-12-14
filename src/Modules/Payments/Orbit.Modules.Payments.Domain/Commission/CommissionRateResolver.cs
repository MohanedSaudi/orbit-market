using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Commission;

internal sealed record CommissionRateResolution(
    decimal EffectiveRate,
    decimal CategoryBaseRate,
    decimal TierReductionRate,
    decimal PlanReductionRate,
    decimal GlobalFloorRate,
    Money MinItemFee);

/// <summary>
/// Pure deterministic resolver for dynamic commission rates:
/// <c>EffectiveRate = max(GlobalFloorRate, CategoryBaseRate - TierReductionRate - PlanReductionRate)</c>,
/// plus per-line minimum item fee enforcement at settlement.
/// </summary>
internal static class CommissionRateResolver
{
    public static CommissionRateResolution Resolve(
        CategoryCommissionRate? categoryRate,
        VendorCommissionProfile? vendorProfile,
        CommissionPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);

        decimal baseRate = categoryRate?.BaseRate ?? policy.DefaultBaseRate;
        decimal tierReduction = vendorProfile?.TierReductionRate ?? 0m;
        decimal planReduction = vendorProfile?.PlanReductionRate ?? 0m;
        decimal rawRate = baseRate - tierReduction - planReduction;
        decimal effectiveRate = Math.Clamp(Math.Max(policy.GlobalFloorRate, rawRate), policy.GlobalFloorRate, 1m);
        Money minItemFee = categoryRate?.MinItemFee ?? policy.DefaultMinItemFee;

        return new CommissionRateResolution(
            EffectiveRate: effectiveRate,
            CategoryBaseRate: baseRate,
            TierReductionRate: tierReduction,
            PlanReductionRate: planReduction,
            GlobalFloorRate: policy.GlobalFloorRate,
            MinItemFee: minItemFee);
    }

    /// <summary>
    /// Calculates exact minor-unit commission for a single active order line using its frozen rate and
    /// optional frozen minimum item fee, capped at the line's net goods amount.
    /// </summary>
    public static Result<Money> CalculateLineCommission(
        Money netAmount,
        Quantity quantity,
        decimal frozenEffectiveRate,
        Money? frozenMinItemFee = null)
    {
        ArgumentNullException.ThrowIfNull(netAmount);
        ArgumentNullException.ThrowIfNull(quantity);

        if (frozenEffectiveRate < 0m || frozenEffectiveRate > 1m)
        {
            return CommissionErrors.InvalidEffectiveRate;
        }

        if (frozenMinItemFee is not null)
        {
            if (frozenMinItemFee.MinorUnits < 0)
            {
                return CommissionErrors.InvalidMinItemFee;
            }

            if (frozenMinItemFee.Currency != netAmount.Currency)
            {
                return CommissionErrors.CurrencyMismatch;
            }
        }

        if (netAmount.MinorUnits == 0 || quantity.IsZero)
        {
            return Result.Success(Money.Zero(netAmount.Currency));
        }

        long percentageMinorUnits = Money.RoundBankers(netAmount.MinorUnits * frozenEffectiveRate);
        long minItemFeeTotalMinorUnits = frozenMinItemFee is null || frozenMinItemFee.MinorUnits == 0
            ? 0L
            : checked(frozenMinItemFee.MinorUnits * quantity.Value);

        long commissionMinorUnits = Math.Clamp(
            Math.Max(percentageMinorUnits, minItemFeeTotalMinorUnits),
            0L,
            netAmount.MinorUnits);

        return Money.FromMinorUnits(commissionMinorUnits, netAmount.Currency);
    }
}
