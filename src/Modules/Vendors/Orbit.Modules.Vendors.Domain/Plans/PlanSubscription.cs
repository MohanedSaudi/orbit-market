using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Domain.Plans.Events;
using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Domain.Plans;

internal sealed class PlanSubscription : AggregateRoot<StoreId>
{
    public const decimal DefaultProCommissionReductionRate = 0.01m;

    private PlanSubscription()
    {
    }

    private PlanSubscription(StoreId storeId, DateTimeOffset createdAt) : base(storeId)
    {
        Plan = SubscriptionPlan.Basic;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    public SubscriptionPlan Plan { get; private set; }
    public Money? MonthlyFee { get; private set; }
    public decimal CommissionReductionRate { get; private set; }
    public DateTimeOffset? StartedAt { get; private set; }
    public DateTimeOffset? CurrentPeriodEndsAt { get; private set; }
    public DateTimeOffset? CancelledAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public static Result<PlanSubscription> CreateDefault(StoreId storeId, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        return storeId is null ? PlanErrors.StoreRequired : Result.Success(new PlanSubscription(storeId, timeProvider.GetUtcNow()));
    }

    public Result SubscribePro(Money monthlyFee, TimeProvider timeProvider, decimal commissionReductionRate = DefaultProCommissionReductionRate)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        if (Plan == SubscriptionPlan.Pro)
        {
            return PlanErrors.AlreadySubscribedToPro;
        }

        if (monthlyFee is null || monthlyFee.IsZero)
        {
            return PlanErrors.MonthlyFeeRequired;
        }

        if (commissionReductionRate is <= 0m or >= 1m)
        {
            return PlanErrors.InvalidCommissionReduction;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        SubscriptionPlan previousPlan = Plan;
        Plan = SubscriptionPlan.Pro;
        MonthlyFee = monthlyFee;
        CommissionReductionRate = commissionReductionRate;
        StartedAt = now;
        CurrentPeriodEndsAt = now.AddMonths(1);
        CancelledAt = null;
        UpdatedAt = now;

        RaiseDomainEvent(new VendorPlanChangedDomainEvent(StronglyTypedId.NewGuid(timeProvider), now, Id, previousPlan, Plan, CommissionReductionRate));
        return Result.Success();
    }

    public Result CancelPro(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        if (Plan != SubscriptionPlan.Pro)
        {
            return PlanErrors.NotSubscribedToPro;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        SubscriptionPlan previousPlan = Plan;
        Plan = SubscriptionPlan.Basic;
        MonthlyFee = null;
        CommissionReductionRate = 0m;
        CurrentPeriodEndsAt = null;
        CancelledAt = now;
        UpdatedAt = now;

        RaiseDomainEvent(new VendorPlanChangedDomainEvent(StronglyTypedId.NewGuid(timeProvider), now, Id, previousPlan, Plan, CommissionReductionRate));
        return Result.Success();
    }
}
