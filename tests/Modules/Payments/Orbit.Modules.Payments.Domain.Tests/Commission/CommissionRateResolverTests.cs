using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.Commission;

namespace Orbit.Modules.Payments.Domain.Tests.Commission;

public sealed class CommissionRateResolverTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Resolve_Fashion12PercentMinusSilver1PercentMinusPro1Percent_Returns10Percent()
    {
        FakeTimeProvider clock = new(BaseNow);
        CategoryCommissionRate fashion = CategoryCommissionRate.Create(
            Guid.CreateVersion7(),
            "Fashion",
            0.12m,
            Money.FromMinorUnits(500, Currency.Egp).Value,
            Guid.CreateVersion7(),
            clock).Value;

        VendorCommissionProfile vendor = VendorCommissionProfile.CreateDefault(Guid.CreateVersion7(), clock).Value;
        vendor.ApplyTierChange("Silver", 0.01m, 1, clock);
        vendor.ApplyPlanChange("Pro", 0.01m, 1, clock);

        CommissionRateResolution resolved = CommissionRateResolver.Resolve(fashion, vendor, CommissionPolicy.Default);

        Assert.Equal(0.10m, resolved.EffectiveRate);
        Assert.Equal(0.12m, resolved.CategoryBaseRate);
        Assert.Equal(0.01m, resolved.TierReductionRate);
        Assert.Equal(0.01m, resolved.PlanReductionRate);
        Assert.Equal(0.03m, resolved.GlobalFloorRate);
        Assert.Equal(500L, resolved.MinItemFee.MinorUnits);
    }

    [Fact]
    public void Resolve_Groceries5PercentMinusGold2PercentMinusPro1Percent_ClampsTo3PercentGlobalFloor()
    {
        FakeTimeProvider clock = new(BaseNow);
        CategoryCommissionRate groceries = CategoryCommissionRate.Create(
            Guid.CreateVersion7(),
            "Groceries",
            0.05m,
            Money.Zero(Currency.Egp),
            Guid.CreateVersion7(),
            clock).Value;

        VendorCommissionProfile vendor = VendorCommissionProfile.CreateDefault(Guid.CreateVersion7(), clock).Value;
        vendor.ApplyTierChange("Gold", 0.02m, 1, clock);
        vendor.ApplyPlanChange("Pro", 0.01m, 1, clock);

        CommissionRateResolution resolved = CommissionRateResolver.Resolve(groceries, vendor, CommissionPolicy.Default);

        Assert.Equal(0.03m, resolved.EffectiveRate);
    }

    [Fact]
    public void Resolve_WhenCategoryAndProfileMissing_UsesPolicyDefaults()
    {
        CommissionRateResolution resolved = CommissionRateResolver.Resolve(
            categoryRate: null,
            vendorProfile: null,
            CommissionPolicy.Default);

        Assert.Equal(CommissionPolicy.Default.DefaultBaseRate, resolved.EffectiveRate);
        Assert.Equal(0m, resolved.TierReductionRate);
        Assert.Equal(0m, resolved.PlanReductionRate);
        Assert.Equal(Money.Zero(Currency.Egp), resolved.MinItemFee);
    }

    [Fact]
    public void CalculateLineCommission_EnforcesMinItemFeePerUnitAndCapsAtNetAmount()
    {
        // Percentage fee: 10% of 100.00 EGP (10000 minor) = 1000 minor > min item fee 300 * 1
        Money netHigh = Money.FromMinorUnits(10_000, Currency.Egp).Value;
        Money minFee = Money.FromMinorUnits(300, Currency.Egp).Value;
        Result<Money> pctWins = CommissionRateResolver.CalculateLineCommission(
            netHigh,
            Quantity.CreatePositive(1).Value,
            0.10m,
            minFee);
        Assert.True(pctWins.IsSuccess);
        Assert.Equal(1_000L, pctWins.Value.MinorUnits);

        // Min item fee wins: 10% of 20.00 EGP (2000 minor) = 200 minor < min fee 300 * 2 = 600 minor
        Money netLow = Money.FromMinorUnits(2_000, Currency.Egp).Value;
        Result<Money> minFeeWins = CommissionRateResolver.CalculateLineCommission(
            netLow,
            Quantity.CreatePositive(2).Value,
            0.10m,
            minFee);
        Assert.True(minFeeWins.IsSuccess);
        Assert.Equal(600L, minFeeWins.Value.MinorUnits);

        // Capped at net amount: min fee 300 * 2 = 600 minor > net 400 minor -> capped at 400
        Money netTiny = Money.FromMinorUnits(400, Currency.Egp).Value;
        Result<Money> capped = CommissionRateResolver.CalculateLineCommission(
            netTiny,
            Quantity.CreatePositive(2).Value,
            0.10m,
            minFee);
        Assert.True(capped.IsSuccess);
        Assert.Equal(400L, capped.Value.MinorUnits);

        // Zero net amount yields zero commission even when min item fee > 0
        Result<Money> zeroNet = CommissionRateResolver.CalculateLineCommission(
            Money.Zero(Currency.Egp),
            Quantity.CreatePositive(3).Value,
            0.10m,
            minFee);
        Assert.True(zeroNet.IsSuccess);
        Assert.Equal(0L, zeroNet.Value.MinorUnits);
    }
}
