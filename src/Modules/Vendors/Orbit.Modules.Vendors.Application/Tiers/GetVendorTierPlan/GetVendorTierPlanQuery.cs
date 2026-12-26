using FluentValidation;

using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Application.Abstractions;
using Orbit.Modules.Vendors.Application.Plans;
using Orbit.Modules.Vendors.Application.Stores;
using Orbit.Modules.Vendors.Contracts.Dtos;
using Orbit.Modules.Vendors.Domain.Plans;
using Orbit.Modules.Vendors.Domain.Stores;
using Orbit.Modules.Vendors.Domain.Tiers;

namespace Orbit.Modules.Vendors.Application.Tiers.GetVendorTierPlan;

internal sealed record GetVendorTierPlanQuery(
    Guid StoreId,
    Guid RequestingUserId,
    bool IsAdmin) : IQuery<VendorTierPlanDto>;

internal sealed class GetVendorTierPlanQueryValidator : AbstractValidator<GetVendorTierPlanQuery>
{
    public GetVendorTierPlanQueryValidator()
    {
        RuleFor(x => x.StoreId)
            .NotEmpty()
            .WithErrorCode("Vendors.Store.IdRequired");

        RuleFor(x => x.RequestingUserId)
            .NotEmpty()
            .WithErrorCode("Vendors.Store.UnauthorizedStoreAction");
    }
}

internal sealed class GetVendorTierPlanQueryHandler(
    IVendorTierPlanReadRepository tierPlanReadRepository,
    IStoreReadRepository storeReadRepository,
    IOptions<VendorsPlanOptions> planOptions,
    TimeProvider timeProvider)
    : IQueryHandler<GetVendorTierPlanQuery, VendorTierPlanDto>
{
    public async Task<Result<VendorTierPlanDto>> HandleAsync(
        GetVendorTierPlanQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        VendorTierPlanState? state = await tierPlanReadRepository
            .GetByStoreIdAsync(request.StoreId, cancellationToken)
            .ConfigureAwait(false);
        if (state is null)
        {
            return StoreUseCaseErrors.StoreNotFound;
        }

        if (!request.IsAdmin)
        {
            bool isMember = await storeReadRepository
                .IsStoreMemberAsync(request.StoreId, request.RequestingUserId, cancellationToken)
                .ConfigureAwait(false);
            if (!isMember)
            {
                return StoreErrors.UnauthorizedStoreAction;
            }
        }

        TierPolicy policy = TierPolicy.Default;
        VendorsPlanOptions opts = planOptions.Value;

        VendorTier currentTier = Enum.TryParse(state.CurrentTier, ignoreCase: true, out VendorTier parsedTier)
            ? parsedTier
            : VendorTier.Bronze;

        RollingMetricsSnapshot snapshot = BuildSnapshot(state, policy, timeProvider);
        RollingMetricsSnapshotDto metricsDto = new(
            snapshot.WindowStart,
            snapshot.WindowEnd,
            snapshot.WindowDays,
            snapshot.CompletedOrders,
            snapshot.CancelledOrders,
            snapshot.LateShipments,
            snapshot.FaultyReturns,
            snapshot.AverageRating,
            snapshot.CancellationRate,
            snapshot.LateShipmentRate,
            snapshot.FaultyReturnRate);

        TierGraceWarningDto? graceWarning = !string.IsNullOrWhiteSpace(state.PendingDowngradeTier) && state.GraceEndsAt.HasValue
            ? new TierGraceWarningDto(
                state.PendingDowngradeTier,
                state.PendingDowngradeTier,
                state.GraceEndsAt.Value,
                state.GraceWarningIssuedAt)
            : null;

        bool isPro = string.Equals(state.Plan, nameof(SubscriptionPlan.Pro), StringComparison.OrdinalIgnoreCase);
        decimal planReductionRate = isPro ? state.PlanCommissionReductionRate ?? 0m : 0m;
        PlanSubscriptionDto subscriptionDto = new(
            state.StoreId,
            isPro ? "Pro" : "Free",
            isPro ? state.MonthlyFeeMinorUnits : null,
            state.MonthlyFeeCurrency ?? opts.ProCurrencyCode,
            planReductionRate,
            isPro ? state.PlanStartedAt : null,
            isPro ? state.CurrentPeriodEndsAt : null);

        decimal tierReductionRate = policy.GetCommissionReductionRate(currentTier);
        decimal rawEffective = opts.DefaultCategoryBaseRate - tierReductionRate - planReductionRate;
        decimal effectiveRate = Math.Clamp(Math.Max(opts.GlobalFloorRate, rawEffective), opts.GlobalFloorRate, 1m);
        CommissionBreakdownDto commissionDto = new(
            opts.GlobalFloorRate,
            opts.DefaultCategoryBaseRate,
            tierReductionRate,
            planReductionRate,
            effectiveRate);

        return Result.Success(new VendorTierPlanDto(
            state.StoreId,
            currentTier.ToString(),
            metricsDto,
            MapThresholds(policy.Silver),
            MapThresholds(policy.Gold),
            graceWarning,
            subscriptionDto,
            commissionDto,
            opts.ProMonthlyFeeMinorUnits,
            opts.ProCurrencyCode,
            opts.ProCommissionReductionRate));
    }

    private static RollingMetricsSnapshot BuildSnapshot(
        VendorTierPlanState state,
        TierPolicy policy,
        TimeProvider timeProvider)
    {
        if (state.WindowEnd.HasValue && state.WindowDays is > 0)
        {
            Result<RollingMetricsSnapshot> parsed = RollingMetricsSnapshot.Create(
                state.WindowEnd.Value,
                state.CompletedOrders ?? 0,
                state.CancelledOrders ?? 0,
                state.LateShipments ?? 0,
                state.FaultyReturns ?? 0,
                state.AverageRating ?? 0m,
                state.WindowDays.Value);
            if (parsed.IsSuccess)
            {
                return parsed.Value;
            }
        }

        return RollingMetricsSnapshot.Create(
            timeProvider.GetUtcNow(),
            completedOrders: 0,
            cancelledOrders: 0,
            lateShipments: 0,
            faultyReturns: 0,
            averageRating: 0m,
            windowDays: policy.RollingWindowDays).Value;
    }

    private static TierThresholdDto MapThresholds(TierCriteria criteria) =>
        new(
            criteria.MinCompletedOrders,
            criteria.MinAverageRating,
            criteria.MaxCancellationRate,
            criteria.MaxLateShipmentRate,
            criteria.MaxFaultyReturnRate,
            criteria.CommissionReductionRate);
}
