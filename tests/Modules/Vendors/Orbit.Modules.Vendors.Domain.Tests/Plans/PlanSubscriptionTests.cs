using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Domain.Plans;
using Orbit.Modules.Vendors.Domain.Plans.Events;
using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Domain.Tests.Plans;

public sealed class PlanSubscriptionTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 11, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CreateDefault_StartsOnBasicWithZeroReductionAndNoEvents()
    {
        FakeTimeProvider clock = new(BaseNow);
        StoreId storeId = StoreId.New(clock);

        Result<PlanSubscription> result = PlanSubscription.CreateDefault(storeId, clock);

        Assert.True(result.IsSuccess);
        Assert.Equal(SubscriptionPlan.Basic, result.Value.Plan);
        Assert.Equal(0m, result.Value.CommissionReductionRate);
        Assert.Null(result.Value.MonthlyFee);
        Assert.Empty(result.Value.DomainEvents);
    }

    [Fact]
    public void SubscribePro_AppliesProPlanReductionAndEmitsVendorPlanChanged()
    {
        FakeTimeProvider clock = new(BaseNow);
        PlanSubscription subscription = PlanSubscription.CreateDefault(StoreId.New(clock), clock).Value;
        Money monthlyFee = Money.FromMajorUnits(499m, Currency.Egp).Value;

        Result result = subscription.SubscribePro(monthlyFee, clock);

        Assert.True(result.IsSuccess);
        Assert.Equal(SubscriptionPlan.Pro, subscription.Plan);
        Assert.Equal(monthlyFee, subscription.MonthlyFee);
        Assert.Equal(0.01m, subscription.CommissionReductionRate);
        Assert.Equal(BaseNow, subscription.StartedAt);
        Assert.Equal(BaseNow.AddMonths(1), subscription.CurrentPeriodEndsAt);
        Assert.Null(subscription.CancelledAt);

        VendorPlanChangedDomainEvent raised = Assert.Single(subscription.DomainEvents.OfType<VendorPlanChangedDomainEvent>());
        Assert.Equal(subscription.Id, raised.StoreId);
        Assert.Equal(SubscriptionPlan.Basic, raised.PreviousPlan);
        Assert.Equal(SubscriptionPlan.Pro, raised.NewPlan);
        Assert.Equal(0.01m, raised.CommissionReductionRate);
    }

    [Fact]
    public void SubscribePro_WhenAlreadyProOrInvalidInputs_ReturnsExpectedError()
    {
        FakeTimeProvider clock = new(BaseNow);
        PlanSubscription subscription = PlanSubscription.CreateDefault(StoreId.New(clock), clock).Value;
        Money fee = Money.FromMajorUnits(499m, Currency.Egp).Value;

        Assert.Equal(PlanErrors.MonthlyFeeRequired, subscription.SubscribePro(Money.Zero(Currency.Egp), clock).Error);
        Assert.Equal(PlanErrors.InvalidCommissionReduction, subscription.SubscribePro(fee, clock, 0m).Error);
        Assert.Equal(PlanErrors.InvalidCommissionReduction, subscription.SubscribePro(fee, clock, 1m).Error);

        Assert.True(subscription.SubscribePro(fee, clock).IsSuccess);
        Assert.Equal(PlanErrors.AlreadySubscribedToPro, subscription.SubscribePro(fee, clock).Error);
    }

    [Fact]
    public void CancelPro_RevertsToBasicAndEmitsVendorPlanChanged()
    {
        FakeTimeProvider clock = new(BaseNow);
        PlanSubscription subscription = PlanSubscription.CreateDefault(StoreId.New(clock), clock).Value;
        Money fee = Money.FromMajorUnits(499m, Currency.Egp).Value;
        Assert.True(subscription.SubscribePro(fee, clock).IsSuccess);
        subscription.ClearDomainEvents();

        clock.Advance(TimeSpan.FromDays(10));
        Result result = subscription.CancelPro(clock);

        Assert.True(result.IsSuccess);
        Assert.Equal(SubscriptionPlan.Basic, subscription.Plan);
        Assert.Null(subscription.MonthlyFee);
        Assert.Equal(0m, subscription.CommissionReductionRate);
        Assert.Equal(clock.GetUtcNow(), subscription.CancelledAt);
        Assert.Null(subscription.CurrentPeriodEndsAt);

        VendorPlanChangedDomainEvent raised = Assert.Single(subscription.DomainEvents.OfType<VendorPlanChangedDomainEvent>());
        Assert.Equal(SubscriptionPlan.Pro, raised.PreviousPlan);
        Assert.Equal(SubscriptionPlan.Basic, raised.NewPlan);
        Assert.Equal(0m, raised.CommissionReductionRate);
    }

    [Fact]
    public void CancelPro_WhenOnBasic_ReturnsConflict_AndResubscribeAfterCancelSucceeds()
    {
        FakeTimeProvider clock = new(BaseNow);
        PlanSubscription subscription = PlanSubscription.CreateDefault(StoreId.New(clock), clock).Value;
        Money fee = Money.FromMajorUnits(499m, Currency.Egp).Value;

        Assert.Equal(PlanErrors.NotSubscribedToPro, subscription.CancelPro(clock).Error);

        Assert.True(subscription.SubscribePro(fee, clock).IsSuccess);
        Assert.True(subscription.CancelPro(clock).IsSuccess);
        subscription.ClearDomainEvents();

        Result resubscribe = subscription.SubscribePro(fee, clock);
        Assert.True(resubscribe.IsSuccess);
        Assert.Equal(SubscriptionPlan.Pro, subscription.Plan);
        Assert.Single(subscription.DomainEvents.OfType<VendorPlanChangedDomainEvent>());
    }
}
