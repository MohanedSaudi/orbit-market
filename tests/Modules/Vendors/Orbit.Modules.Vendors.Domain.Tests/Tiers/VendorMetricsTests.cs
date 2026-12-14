using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Domain.Stores;
using Orbit.Modules.Vendors.Domain.Tiers;
using Orbit.Modules.Vendors.Domain.Tiers.Events;

namespace Orbit.Modules.Vendors.Domain.Tests.Tiers;

public sealed class VendorMetricsTests
{
    private static readonly DateTimeOffset Month1 = new(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CreateForStore_DefaultsToBronzeWithNoGraceOrEvents()
    {
        FakeTimeProvider clock = new(Month1);
        StoreId storeId = StoreId.New(clock);

        Result<VendorMetrics> result = VendorMetrics.CreateForStore(storeId, clock);

        Assert.True(result.IsSuccess);
        Assert.Equal(VendorTier.Bronze, result.Value.CurrentTier);
        Assert.False(result.Value.IsInDowngradeGrace);
        Assert.Empty(result.Value.DomainEvents);
    }

    [Fact]
    public void EvaluateTier_UpgradeAppliesImmediatelyAndEmitsVendorTierChanged()
    {
        FakeTimeProvider clock = new(Month1);
        VendorMetrics metrics = VendorMetrics.CreateForStore(StoreId.New(clock), clock).Value;

        Result<TierEvaluationOutcome> outcome = metrics.EvaluateTier(SilverSnapshot(clock.GetUtcNow()), TierPolicy.Default, clock);

        Assert.True(outcome.IsSuccess);
        Assert.Equal(TierTransitionKind.Upgraded, outcome.Value.Kind);
        Assert.Equal(VendorTier.Bronze, outcome.Value.PreviousTier);
        Assert.Equal(VendorTier.Silver, outcome.Value.EffectiveTier);
        Assert.False(outcome.Value.WarningIssued);
        Assert.Equal(VendorTier.Silver, metrics.CurrentTier);

        VendorTierChangedDomainEvent raised = Assert.Single(metrics.DomainEvents.OfType<VendorTierChangedDomainEvent>());
        Assert.Equal(metrics.Id, raised.StoreId);
        Assert.Equal(VendorTier.Bronze, raised.PreviousTier);
        Assert.Equal(VendorTier.Silver, raised.NewTier);
        Assert.Equal(0.01m, raised.CommissionReductionRate);
    }

    [Fact]
    public void EvaluateTier_SilverDropsBelowThreshold_HoldsTierForOneGraceMonthWithWarning()
    {
        FakeTimeProvider clock = new(Month1);
        VendorMetrics metrics = CreateAtTier(clock, VendorTier.Silver);
        metrics.ClearDomainEvents();

        clock.Advance(TimeSpan.FromDays(31)); // 2026-11-01
        DateTimeOffset runAt = clock.GetUtcNow();

        Result<TierEvaluationOutcome> outcome = metrics.EvaluateTier(BronzeSnapshot(runAt), TierPolicy.Default, clock);

        Assert.True(outcome.IsSuccess);
        Assert.Equal(TierTransitionKind.DowngradeGraceWarning, outcome.Value.Kind);
        Assert.Equal(VendorTier.Silver, outcome.Value.EffectiveTier);
        Assert.Equal(VendorTier.Bronze, outcome.Value.QualifiedTier);
        Assert.True(outcome.Value.WarningIssued);
        Assert.Equal(runAt.AddMonths(1), outcome.Value.GraceEndsAt);
        Assert.Equal(VendorTier.Silver, metrics.CurrentTier);
        Assert.True(metrics.IsInDowngradeGrace);
        Assert.Equal(VendorTier.Bronze, metrics.PendingDowngradeTier);
        Assert.Empty(metrics.DomainEvents);
    }

    [Fact]
    public void EvaluateTier_RetryDuringGraceMonth_DoesNotDowngradeEarly()
    {
        FakeTimeProvider clock = new(Month1);
        VendorMetrics metrics = CreateAtTier(clock, VendorTier.Silver);
        metrics.ClearDomainEvents();

        clock.Advance(TimeSpan.FromDays(31)); // 2026-11-01: grace starts, ends 2026-12-01
        DateTimeOffset graceStart = clock.GetUtcNow();
        Assert.True(metrics.EvaluateTier(BronzeSnapshot(graceStart), TierPolicy.Default, clock).IsSuccess);

        clock.Advance(TimeSpan.FromDays(15)); // 2026-11-16: still inside grace month
        Result<TierEvaluationOutcome> retryOutcome = metrics.EvaluateTier(BronzeSnapshot(clock.GetUtcNow()), TierPolicy.Default, clock);

        Assert.True(retryOutcome.IsSuccess);
        Assert.Equal(TierTransitionKind.DowngradeGraceWarning, retryOutcome.Value.Kind);
        Assert.Equal(VendorTier.Silver, metrics.CurrentTier);
        Assert.Equal(graceStart.AddMonths(1), metrics.GraceEndsAt);
        Assert.Empty(metrics.DomainEvents);
    }

    [Fact]
    public void EvaluateTier_StillBelowThresholdAfterGraceMonth_AppliesDowngradeAndEmitsEvent()
    {
        FakeTimeProvider clock = new(Month1);
        VendorMetrics metrics = CreateAtTier(clock, VendorTier.Silver);
        metrics.ClearDomainEvents();

        clock.Advance(TimeSpan.FromDays(31)); // 2026-11-01: grace starts
        Assert.True(metrics.EvaluateTier(BronzeSnapshot(clock.GetUtcNow()), TierPolicy.Default, clock).IsSuccess);

        clock.Advance(TimeSpan.FromDays(30)); // 2026-12-01: grace ends
        Result<TierEvaluationOutcome> outcome = metrics.EvaluateTier(BronzeSnapshot(clock.GetUtcNow()), TierPolicy.Default, clock);

        Assert.True(outcome.IsSuccess);
        Assert.Equal(TierTransitionKind.Downgraded, outcome.Value.Kind);
        Assert.Equal(VendorTier.Silver, outcome.Value.PreviousTier);
        Assert.Equal(VendorTier.Bronze, outcome.Value.EffectiveTier);
        Assert.False(outcome.Value.WarningIssued);
        Assert.Equal(VendorTier.Bronze, metrics.CurrentTier);
        Assert.False(metrics.IsInDowngradeGrace);

        VendorTierChangedDomainEvent raised = Assert.Single(metrics.DomainEvents.OfType<VendorTierChangedDomainEvent>());
        Assert.Equal(VendorTier.Silver, raised.PreviousTier);
        Assert.Equal(VendorTier.Bronze, raised.NewTier);
        Assert.Equal(0m, raised.CommissionReductionRate);
    }

    [Fact]
    public void EvaluateTier_RecoversDuringGraceMonth_ClearsGraceAndKeepsSilver()
    {
        FakeTimeProvider clock = new(Month1);
        VendorMetrics metrics = CreateAtTier(clock, VendorTier.Silver);
        metrics.ClearDomainEvents();

        clock.Advance(TimeSpan.FromDays(31)); // 2026-11-01: grace starts
        Assert.True(metrics.EvaluateTier(BronzeSnapshot(clock.GetUtcNow()), TierPolicy.Default, clock).IsSuccess);

        clock.Advance(TimeSpan.FromDays(30)); // 2026-12-01: recovered to Silver
        Result<TierEvaluationOutcome> outcome = metrics.EvaluateTier(SilverSnapshot(clock.GetUtcNow()), TierPolicy.Default, clock);

        Assert.True(outcome.IsSuccess);
        Assert.Equal(TierTransitionKind.Unchanged, outcome.Value.Kind);
        Assert.Equal(VendorTier.Silver, metrics.CurrentTier);
        Assert.False(metrics.IsInDowngradeGrace);
        Assert.Empty(metrics.DomainEvents);
    }

    [Fact]
    public void EvaluateTier_UpgradesFromGraceState_ClearsGraceAndEmitsVendorTierChanged()
    {
        FakeTimeProvider clock = new(Month1);
        VendorMetrics metrics = CreateAtTier(clock, VendorTier.Silver);
        metrics.ClearDomainEvents();

        clock.Advance(TimeSpan.FromDays(31)); // 2026-11-01: grace starts
        Assert.True(metrics.EvaluateTier(BronzeSnapshot(clock.GetUtcNow()), TierPolicy.Default, clock).IsSuccess);

        clock.Advance(TimeSpan.FromDays(30)); // 2026-12-01: jumps to Gold
        Result<TierEvaluationOutcome> outcome = metrics.EvaluateTier(GoldSnapshot(clock.GetUtcNow()), TierPolicy.Default, clock);

        Assert.True(outcome.IsSuccess);
        Assert.Equal(TierTransitionKind.Upgraded, outcome.Value.Kind);
        Assert.Equal(VendorTier.Gold, metrics.CurrentTier);
        Assert.False(metrics.IsInDowngradeGrace);

        VendorTierChangedDomainEvent raised = Assert.Single(metrics.DomainEvents.OfType<VendorTierChangedDomainEvent>());
        Assert.Equal(VendorTier.Silver, raised.PreviousTier);
        Assert.Equal(VendorTier.Gold, raised.NewTier);
        Assert.Equal(0.02m, raised.CommissionReductionRate);
    }

    [Fact]
    public void EvaluateTier_WindowMismatch_ReturnsValidationError()
    {
        FakeTimeProvider clock = new(Month1);
        VendorMetrics metrics = VendorMetrics.CreateForStore(StoreId.New(clock), clock).Value;
        RollingMetricsSnapshot wrongWindow = RollingMetricsSnapshot.Create(clock.GetUtcNow(), 150, 0, 0, 0, 4.5m, windowDays: 30).Value;

        Result<TierEvaluationOutcome> outcome = metrics.EvaluateTier(wrongWindow, TierPolicy.Default, clock);

        Assert.True(outcome.IsFailure);
        Assert.Equal(TierErrors.WindowMismatch, outcome.Error);
    }

    private static VendorMetrics CreateAtTier(FakeTimeProvider clock, VendorTier tier)
    {
        VendorMetrics metrics = VendorMetrics.CreateForStore(StoreId.New(clock), clock).Value;
        RollingMetricsSnapshot snapshot = tier switch
        {
            VendorTier.Gold => GoldSnapshot(clock.GetUtcNow()),
            VendorTier.Silver => SilverSnapshot(clock.GetUtcNow()),
            _ => BronzeSnapshot(clock.GetUtcNow()),
        };

        Assert.True(metrics.EvaluateTier(snapshot, TierPolicy.Default, clock).IsSuccess);
        Assert.Equal(tier, metrics.CurrentTier);
        return metrics;
    }

    private static RollingMetricsSnapshot BronzeSnapshot(DateTimeOffset asOf) =>
        RollingMetricsSnapshot.Create(asOf, completedOrders: 40, cancelledOrders: 2, lateShipments: 1, faultyReturns: 1, averageRating: 4.1m).Value;

    private static RollingMetricsSnapshot SilverSnapshot(DateTimeOffset asOf) =>
        RollingMetricsSnapshot.Create(asOf, completedOrders: 150, cancelledOrders: 2, lateShipments: 3, faultyReturns: 2, averageRating: 4.5m).Value;

    private static RollingMetricsSnapshot GoldSnapshot(DateTimeOffset asOf) =>
        RollingMetricsSnapshot.Create(asOf, completedOrders: 600, cancelledOrders: 4, lateShipments: 5, faultyReturns: 3, averageRating: 4.8m).Value;
}
