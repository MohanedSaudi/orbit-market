using System.Diagnostics;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Application.Coupons.RedeemCoupon;
using Orbit.Modules.Pricing.Application.Promotions.ReservePromotionBudgets;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Domain.Coupons;
using Orbit.Modules.Pricing.Domain.Promotions;

namespace Orbit.Modules.Pricing.Application.IntegrationEventHandlers;

internal sealed class OnOrderGroupPlacedHandler(
    ICouponRepository couponRepository,
    IPromotionRepository promotionRepository,
    IAtomicCouponCounter atomicCouponCounter,
    IPricingOutbox outbox,
    TimeProvider timeProvider,
    ILogger<OnOrderGroupPlacedHandler> logger,
    ILogger<RedeemCouponCommandHandler>? redeemLogger = null)
    : IIntegrationEventHandler<OrderGroupPlacedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<OrderGroupPlacedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        OrderGroupPlacedIntegrationEvent message = context.Message;

        using Activity? activity = PricingTelemetry.ActivitySource.StartActivity("pricing.on_order_group_placed");
        activity?.SetTag("orbit.pricing.order_group_id", message.OrderGroupId);

        if (message.OrderGroupId == Guid.Empty || message.BuyerId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException(
                "OrderGroupPlaced event has an empty OrderGroupId or BuyerId.");
        }

        string couponOutcome = await ConfirmCouponRedemptionAsync(message, cancellationToken).ConfigureAwait(false);
        string promotionOutcome = await ConfirmPromotionBudgetsAsync(message, cancellationToken).ConfigureAwait(false);

        PricingTelemetry.OrderGroupPlacedConfirmed(logger, message.OrderGroupId, couponOutcome, promotionOutcome);
    }

    private async Task<string> ConfirmCouponRedemptionAsync(
        OrderGroupPlacedIntegrationEvent message,
        CancellationToken cancellationToken)
    {
        if (message.AppliedCouponId is not Guid couponId
            || couponId == Guid.Empty
            || message.AppliedCouponDiscountMinorUnits <= 0)
        {
            return "none";
        }

        RedeemCouponCommandHandler redeemer = new(
            couponRepository,
            atomicCouponCounter,
            outbox,
            timeProvider,
            redeemLogger ?? NullLogger<RedeemCouponCommandHandler>.Instance);

        Result<RedeemCouponResultDto> result = await redeemer
            .HandleAsync(
                new RedeemCouponCommand(
                    couponId,
                    message.BuyerId,
                    message.OrderGroupId,
                    message.AppliedCouponDiscountMinorUnits,
                    message.CurrencyCode),
                cancellationToken)
            .ConfigureAwait(false);

        if (result.IsFailure)
        {
            if (result.Error == CouponErrors.RedemptionAlreadyExists)
            {
                return "already_redeemed";
            }

            PricingTelemetry.OrderGroupPlacedConfirmationRejected(
                logger,
                message.OrderGroupId,
                "coupon",
                result.Error.Code,
                result.Error.Description);
            return $"failed:{result.Error.Code}";
        }

        if (!result.Value.Succeeded)
        {
            PricingTelemetry.OrderGroupPlacedConfirmationRejected(
                logger,
                message.OrderGroupId,
                "coupon",
                result.Value.ErrorCode ?? "Pricing.Coupon.Rejected",
                result.Value.ErrorDescription ?? "Coupon redemption rejected.");
            return $"rejected:{result.Value.ErrorCode}";
        }

        return "redeemed";
    }

    private async Task<string> ConfirmPromotionBudgetsAsync(
        OrderGroupPlacedIntegrationEvent message,
        CancellationToken cancellationToken)
    {
        if (message.AppliedPromotions is null || message.AppliedPromotions.Count == 0)
        {
            return "none";
        }

        List<PromotionBudgetLineDto> lines =
        [
            .. message.AppliedPromotions
                .Where(static p => p.PromotionId != Guid.Empty && p.DiscountAmountMinorUnits > 0)
                .GroupBy(static p => p.PromotionId)
                .Select(g => new PromotionBudgetLineDto(
                    g.Key,
                    g.Sum(static item => item.DiscountAmountMinorUnits),
                    string.IsNullOrWhiteSpace(g.First().CurrencyCode) ? message.CurrencyCode : g.First().CurrencyCode)),
        ];

        if (lines.Count == 0)
        {
            return "none";
        }

        ReservePromotionBudgetsCommandHandler reserver = new(
            promotionRepository,
            atomicCouponCounter,
            timeProvider,
            outbox);

        Result<ReservePromotionBudgetsResultDto> result = await reserver
            .HandleAsync(
                new ReservePromotionBudgetsCommand(
                    message.OrderGroupId,
                    message.BuyerId,
                    lines),
                cancellationToken)
            .ConfigureAwait(false);

        if (result.IsFailure)
        {
            if (result.Error == PromotionErrors.UsageAlreadyExists)
            {
                return "already_reserved";
            }

            PricingTelemetry.OrderGroupPlacedConfirmationRejected(
                logger,
                message.OrderGroupId,
                "promotion_budget",
                result.Error.Code,
                result.Error.Description);
            return $"failed:{result.Error.Code}";
        }

        if (!result.Value.Succeeded)
        {
            PricingTelemetry.OrderGroupPlacedConfirmationRejected(
                logger,
                message.OrderGroupId,
                "promotion_budget",
                result.Value.ErrorCode ?? "Pricing.Promotion.Rejected",
                result.Value.ErrorDescription ?? "Promotion budget reservation rejected.");
            return $"rejected:{result.Value.ErrorCode}";
        }

        return $"reserved:{result.Value.UsageIds.Count}";
    }
}
