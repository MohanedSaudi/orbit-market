using System.Diagnostics;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Application.Observability;
using Orbit.Modules.Vendors.Application.Stores;
using Orbit.Modules.Vendors.Contracts.Dtos;
using Orbit.Modules.Vendors.Domain.Plans;
using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Application.Plans.SubscribeProPlan;

internal sealed class SubscribeProPlanCommandHandler(
    IStoreRepository storeRepository,
    IPlanSubscriptionRepository planRepository,
    IOptions<VendorsPlanOptions> planOptions,
    TimeProvider timeProvider,
    ILogger<SubscribeProPlanCommandHandler> logger)
    : ICommandHandler<SubscribeProPlanCommand, PlanSubscriptionDto>
{
    public async Task<Result<PlanSubscriptionDto>> HandleAsync(
        SubscribeProPlanCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = VendorsTelemetry.ActivitySource.StartActivity("vendors.subscribe_pro_plan");
        activity?.SetTag("orbit.vendors.store_id", request.StoreId);
        activity?.SetTag("orbit.vendors.actor_user_id", request.ActorUserId);

        StoreId storeId = StoreId.From(request.StoreId);
        Store? store = await storeRepository.GetByIdAsync(storeId, cancellationToken).ConfigureAwait(false);
        if (store is null)
        {
            return StoreUseCaseErrors.StoreNotFound;
        }

        if (!store.IsActiveOwner(request.ActorUserId))
        {
            return StoreErrors.UnauthorizedStoreAction;
        }

        if (!store.IsActive)
        {
            return StoreErrors.StoreSuspended;
        }

        VendorsPlanOptions opts = planOptions.Value;
        Result<Currency> currencyResult = Currency.FromCode(opts.ProCurrencyCode);
        if (currencyResult.IsFailure)
        {
            return currencyResult.Error;
        }

        Result<Money> feeResult = Money.FromMinorUnits(opts.ProMonthlyFeeMinorUnits, currencyResult.Value);
        if (feeResult.IsFailure)
        {
            return feeResult.Error;
        }

        PlanSubscription? subscription = await planRepository.GetByStoreIdAsync(storeId, cancellationToken).ConfigureAwait(false);
        if (subscription is null)
        {
            Result<PlanSubscription> created = PlanSubscription.CreateDefault(storeId, timeProvider);
            if (created.IsFailure)
            {
                return created.Error;
            }

            subscription = created.Value;
            await planRepository.AddAsync(subscription, cancellationToken).ConfigureAwait(false);
        }

        Result subscribeResult = subscription.SubscribePro(feeResult.Value, timeProvider, opts.ProCommissionReductionRate);
        if (subscribeResult.IsFailure)
        {
            return subscribeResult.Error;
        }

        VendorsTelemetry.PlanSubscriptions.Add(1, new KeyValuePair<string, object?>("plan", SubscriptionPlan.Pro.ToString()));
        VendorsLog.ProPlanSubscribed(logger, storeId.Value, request.ActorUserId, subscription.CommissionReductionRate);

        return Result.Success(new PlanSubscriptionDto(
            subscription.Id.Value,
            subscription.Plan.ToString(),
            subscription.MonthlyFee?.MinorUnits,
            subscription.MonthlyFee?.Currency.Code,
            subscription.CommissionReductionRate,
            subscription.StartedAt,
            subscription.CurrentPeriodEndsAt));
    }
}
