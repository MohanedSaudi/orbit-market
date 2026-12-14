using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Domain.Tiers;

namespace Orbit.Modules.Vendors.Domain.Tests.Tiers;

public sealed class TierPolicyTests
{
    private static readonly DateTimeOffset WindowEnd = new(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void DefaultPolicy_MatchesSpecThresholdsAndCommissionReductions()
    {
        TierPolicy policy = TierPolicy.Default;

        Assert.Equal(90, policy.RollingWindowDays);
        Assert.Equal(1, policy.DowngradeGraceMonths);
        Assert.Equal(0m, policy.GetCommissionReductionRate(VendorTier.Bronze));
        Assert.Equal(0.01m, policy.GetCommissionReductionRate(VendorTier.Silver));
        Assert.Equal(0.02m, policy.GetCommissionReductionRate(VendorTier.Gold));
    }

    [Fact]
    public void DetermineQualifiedTier_ExactGoldBoundaries_ReturnsGold()
    {
        // 500 completed, 7 cancelled => 7/507 = 1.38% <= 1.5%; 10 late => 2%; 10 faulty => 2%
        RollingMetricsSnapshot metrics = RollingMetricsSnapshot
            .Create(WindowEnd, completedOrders: 500, cancelledOrders: 7, lateShipments: 10, faultyReturns: 10, averageRating: 4.6m)
            .Value;

        Assert.Equal(VendorTier.Gold, TierPolicy.Default.DetermineQualifiedTier(metrics));
    }

    [Fact]
    public void DetermineQualifiedTier_ExactSilverBoundaries_ReturnsSilver()
    {
        // 100 completed, 3 cancelled => 3/103 = 2.91% <= 3%; 5 late => 5%; 4 faulty => 4%
        RollingMetricsSnapshot metrics = RollingMetricsSnapshot
            .Create(WindowEnd, completedOrders: 100, cancelledOrders: 3, lateShipments: 5, faultyReturns: 4, averageRating: 4.3m)
            .Value;

        Assert.Equal(VendorTier.Silver, TierPolicy.Default.DetermineQualifiedTier(metrics));
    }

    [Theory]
    [InlineData(99, 0, 0, 0, 4.9)]   // Below 100 orders
    [InlineData(120, 0, 0, 0, 4.29)] // Below 4.3 rating
    [InlineData(100, 4, 0, 0, 4.8)]  // 4/104 = 3.85% > 3% cancellations
    [InlineData(100, 0, 6, 0, 4.8)]  // 6/100 = 6% > 5% late shipments
    [InlineData(100, 0, 0, 5, 4.8)]  // 5/100 = 5% > 4% faulty returns
    public void DetermineQualifiedTier_AnySilverCriterionBreached_ReturnsBronze(
        int completedOrders,
        int cancelledOrders,
        int lateShipments,
        int faultyReturns,
        double averageRating)
    {
        RollingMetricsSnapshot metrics = RollingMetricsSnapshot
            .Create(WindowEnd, completedOrders, cancelledOrders, lateShipments, faultyReturns, (decimal)averageRating)
            .Value;

        Assert.Equal(VendorTier.Bronze, TierPolicy.Default.DetermineQualifiedTier(metrics));
    }

    [Theory]
    [InlineData(499, 0, 0, 0, 4.9)]  // Below 500 orders
    [InlineData(500, 0, 0, 0, 4.59)] // Below 4.6 rating
    [InlineData(500, 8, 0, 0, 4.9)]  // 8/508 = 1.57% > 1.5% cancellations
    [InlineData(500, 0, 11, 0, 4.9)] // 11/500 = 2.2% > 2% late shipments
    [InlineData(500, 0, 0, 11, 4.9)] // 11/500 = 2.2% > 2% faulty returns
    public void DetermineQualifiedTier_AnyGoldCriterionBreachedButSilverMet_ReturnsSilver(
        int completedOrders,
        int cancelledOrders,
        int lateShipments,
        int faultyReturns,
        double averageRating)
    {
        RollingMetricsSnapshot metrics = RollingMetricsSnapshot
            .Create(WindowEnd, completedOrders, cancelledOrders, lateShipments, faultyReturns, (decimal)averageRating)
            .Value;

        Assert.Equal(VendorTier.Silver, TierPolicy.Default.DetermineQualifiedTier(metrics));
    }

    [Fact]
    public void RollingMetricsSnapshot_InvalidInputs_ReturnsValidationErrors()
    {
        Assert.Equal(TierErrors.InvalidMetrics, RollingMetricsSnapshot.Create(WindowEnd, -1, 0, 0, 0, 4.5m).Error);
        Assert.Equal(TierErrors.InvalidRating, RollingMetricsSnapshot.Create(WindowEnd, 10, 0, 0, 0, 5.1m).Error);
        Assert.Equal(TierErrors.InvalidRating, RollingMetricsSnapshot.Create(WindowEnd, 10, 0, 0, 0, -0.1m).Error);
        Assert.Equal(TierErrors.InvalidWindow, RollingMetricsSnapshot.Create(WindowEnd, 10, 0, 0, 0, 4.5m, windowDays: 0).Error);

        RollingMetricsSnapshot zeroOrders = RollingMetricsSnapshot.Create(WindowEnd, 0, 0, 0, 0, 0m).Value;
        Assert.Equal(0m, zeroOrders.CancellationRate);
        Assert.Equal(0m, zeroOrders.LateShipmentRate);
        Assert.Equal(0m, zeroOrders.FaultyReturnRate);
        Assert.Equal(WindowEnd.AddDays(-90), zeroOrders.WindowStart);
    }

    [Fact]
    public void TierPolicy_Create_WhenGoldEasierThanSilver_ReturnsInvalidPolicy()
    {
        TierCriteria silver = TierCriteria.Create(100, 4.3m, 0.03m, 0.05m, 0.04m, 0.01m).Value;
        TierCriteria weakerGold = TierCriteria.Create(80, 4.6m, 0.015m, 0.02m, 0.02m, 0.02m).Value;

        Result<TierPolicy> result = TierPolicy.Create(silver, weakerGold);

        Assert.True(result.IsFailure);
        Assert.Equal(TierErrors.InvalidPolicy, result.Error);
    }
}
