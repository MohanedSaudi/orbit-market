using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Domain.Coupons;
using Orbit.Modules.Pricing.Domain.Promotions;

namespace Orbit.Modules.Pricing.Application.Coupons.RevertCouponRedemption;

internal sealed class RevertCouponRedemptionCommandHandler(
    ICouponRepository couponRepository,
    IPromotionRepository promotionRepository,
    IAtomicCouponCounter atomicCouponCounter,
    TimeProvider timeProvider,
    ILogger<RevertCouponRedemptionCommandHandler> logger)
    : ICommandHandler<RevertCouponRedemptionCommand, RevertCouponRedemptionResultDto>
{
    public Task<Result<RevertCouponRedemptionResultDto>> HandleAsync(
        RevertCouponRedemptionCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return RevertInCurrentTransactionAsync(
            request.OrderGroupId,
            request.Reason,
            request.StoreId,
            request.RedemptionId,
            cancellationToken,
            request.PromotionBudgetsOnly);
    }

    internal async Task<Result<RevertCouponRedemptionResultDto>> RevertInCurrentTransactionAsync(
        Guid orderGroupId,
        string reason,
        Guid? storeId,
        Guid? redemptionId,
        CancellationToken cancellationToken,
        bool promotionBudgetsOnly = false)
    {
        using Activity? activity = PricingTelemetry.ActivitySource.StartActivity("pricing.revert_coupon_redemption");
        activity?.SetTag("orbit.pricing.order_group_id", orderGroupId);
        activity?.SetTag("orbit.pricing.store_id", storeId);
        activity?.SetTag("orbit.pricing.redemption_id", redemptionId);

        if (string.IsNullOrWhiteSpace(reason))
        {
            return Result.Failure<RevertCouponRedemptionResultDto>(CouponErrors.InvalidRevertReason);
        }

        string normalizedReason = reason.Trim();

        List<CouponRedemption> couponRedemptions = [];
        if (!promotionBudgetsOnly && redemptionId.HasValue && redemptionId.Value != Guid.Empty)
        {
            CouponRedemption? single = await couponRepository
                .GetRedemptionByIdAsync(CouponRedemptionId.From(redemptionId.Value), cancellationToken)
                .ConfigureAwait(false);

            if (single is null)
            {
                return Result.Failure<RevertCouponRedemptionResultDto>(CouponErrors.RedemptionNotFound);
            }

            if (single.Status == CouponRedemptionStatus.Redeemed)
            {
                couponRedemptions.Add(single);
            }
        }
        else if (!promotionBudgetsOnly && orderGroupId != Guid.Empty)
        {
            IReadOnlyList<CouponRedemption> active = await couponRepository
                .GetActiveRedemptionsByOrderGroupAsync(orderGroupId, storeId, cancellationToken)
                .ConfigureAwait(false);
            couponRedemptions.AddRange(active);
        }

        int revertedCoupons = 0;
        foreach (CouponRedemption redemption in couponRedemptions)
        {
            Result stateResult = redemption.Revert(reason, timeProvider);
            if (stateResult.IsFailure)
            {
                return Result.Failure<RevertCouponRedemptionResultDto>(stateResult.Error);
            }

            Result sqlResult = await atomicCouponCounter
                .TryRevertCouponAsync(redemption.CouponId, redemption.BuyerId, cancellationToken)
                .ConfigureAwait(false);
            if (sqlResult.IsFailure)
            {
                return Result.Failure<RevertCouponRedemptionResultDto>(sqlResult.Error);
            }

            revertedCoupons++;
            PricingTelemetry.CouponReverts.Add(1);
        }

        int revertedPromotions = 0;
        if (orderGroupId != Guid.Empty && !redemptionId.HasValue)
        {
            IReadOnlyList<PromotionBudgetUsage> activeUsages = await promotionRepository
                .GetActiveBudgetUsagesByOrderGroupAsync(orderGroupId, storeId, cancellationToken)
                .ConfigureAwait(false);

            if (activeUsages.Count > 0)
            {
                List<AtomicPromotionBudgetRequest> budgetLines = new(activeUsages.Count);
                foreach (PromotionBudgetUsage usage in activeUsages)
                {
                    Result stateResult = usage.Revert(reason, timeProvider);
                    if (stateResult.IsFailure)
                    {
                        return Result.Failure<RevertCouponRedemptionResultDto>(stateResult.Error);
                    }

                    budgetLines.Add(new AtomicPromotionBudgetRequest(usage.PromotionId, usage.Amount));
                }

                Result budgetRevertResult = await atomicCouponCounter
                    .TryRevertPromotionBudgetsAsync(budgetLines, cancellationToken)
                    .ConfigureAwait(false);
                if (budgetRevertResult.IsFailure)
                {
                    return Result.Failure<RevertCouponRedemptionResultDto>(budgetRevertResult.Error);
                }

                revertedPromotions = activeUsages.Count;
                PricingTelemetry.PromotionBudgetReverts.Add(revertedPromotions);
            }
        }

        if (revertedCoupons > 0 || revertedPromotions > 0)
        {
            PricingTelemetry.CouponAndPromotionReverted(
                logger,
                orderGroupId,
                revertedCoupons,
                revertedPromotions,
                normalizedReason);
        }

        return Result.Success(new RevertCouponRedemptionResultDto(revertedCoupons, revertedPromotions));
    }
}
