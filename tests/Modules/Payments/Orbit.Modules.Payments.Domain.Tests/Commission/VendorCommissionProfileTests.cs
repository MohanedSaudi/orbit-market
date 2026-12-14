using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.Commission;

namespace Orbit.Modules.Payments.Domain.Tests.Commission;

public sealed class VendorCommissionProfileTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CreateDefault_StartsAsBronzeAndBasicWithZeroReductions()
    {
        FakeTimeProvider clock = new(BaseNow);
        Guid vendorId = Guid.CreateVersion7();

        Result<VendorCommissionProfile> result = VendorCommissionProfile.CreateDefault(vendorId, clock);

        Assert.True(result.IsSuccess);
        VendorCommissionProfile profile = result.Value;
        Assert.Equal(vendorId, profile.VendorId);
        Assert.Equal("Bronze", profile.CurrentTier);
        Assert.Equal(0m, profile.TierReductionRate);
        Assert.Equal("Basic", profile.CurrentPlan);
        Assert.Equal(0m, profile.PlanReductionRate);
        Assert.Equal(0L, profile.TierSourceAggregateVersion);
        Assert.Equal(0L, profile.PlanSourceAggregateVersion);
    }

    [Fact]
    public void ApplyTierChangeAndPlanChange_TrackIndependentSourceVersionsAndIgnoreStaleEvents()
    {
        FakeTimeProvider clock = new(BaseNow);
        VendorCommissionProfile profile = VendorCommissionProfile.CreateDefault(Guid.CreateVersion7(), clock).Value;

        Result<bool> tierUpgrade = profile.ApplyTierChange("Gold", 0.02m, aggregateVersion: 5, clock);
        Assert.True(tierUpgrade.IsSuccess);
        Assert.True(tierUpgrade.Value);
        Assert.Equal("Gold", profile.CurrentTier);
        Assert.Equal(0.02m, profile.TierReductionRate);

        // Stale tier event (version 4 < 5) is ignored
        Result<bool> staleTier = profile.ApplyTierChange("Silver", 0.01m, aggregateVersion: 4, clock);
        Assert.True(staleTier.IsSuccess);
        Assert.False(staleTier.Value);
        Assert.Equal("Gold", profile.CurrentTier);
        Assert.Equal(0.02m, profile.TierReductionRate);

        // Plan aggregate has its own version stream (version 1 must NOT be treated as stale against tier version 5)
        Result<bool> planUpgrade = profile.ApplyPlanChange("Pro", 0.01m, aggregateVersion: 1, clock);
        Assert.True(planUpgrade.IsSuccess);
        Assert.True(planUpgrade.Value);
        Assert.Equal("Pro", profile.CurrentPlan);
        Assert.Equal(0.01m, profile.PlanReductionRate);

        // Stale plan event (version 1 < 2 after upgrade to 2) is ignored
        Assert.True(profile.ApplyPlanChange("Basic", 0m, aggregateVersion: 2, clock).Value);
        Result<bool> stalePlan = profile.ApplyPlanChange("Pro", 0.01m, aggregateVersion: 1, clock);
        Assert.True(stalePlan.IsSuccess);
        Assert.False(stalePlan.Value);
        Assert.Equal("Basic", profile.CurrentPlan);
        Assert.Equal(0m, profile.PlanReductionRate);
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(1.01)]
    public void ApplyChanges_WithInvalidReductionRate_ReturnsValidationError(decimal invalidReduction)
    {
        FakeTimeProvider clock = new(BaseNow);
        VendorCommissionProfile profile = VendorCommissionProfile.CreateDefault(Guid.CreateVersion7(), clock).Value;

        Assert.Equal(
            CommissionErrors.InvalidReductionRate.Code,
            profile.ApplyTierChange("Silver", invalidReduction, 1, clock).Error.Code);

        Assert.Equal(
            CommissionErrors.InvalidReductionRate.Code,
            profile.ApplyPlanChange("Pro", invalidReduction, 1, clock).Error.Code);
    }
}
