using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.Coupons;
using Orbit.Modules.Pricing.Domain.Discounts;
using Orbit.Modules.Pricing.Domain.Engine;
using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Pricing.Domain.Promotions;
using Orbit.Modules.Pricing.Domain.Specifications;

namespace Orbit.Modules.Pricing.Application.Engine.PriceCart;

internal static class PricingCandidateMapper
{
    public static Result<PromotionCandidate> ToPromotionCandidate(Promotion promotion)
    {
        ArgumentNullException.ThrowIfNull(promotion);

        PromotionRule rule = promotion.Rule;
        HashSet<SkuId>? skuFilter = rule.TargetSkuIds.Count == 0
            ? null
            : [.. rule.TargetSkuIds.Select(SkuId.From)];

        Result<IDiscountStrategy> strategyResult = BuildStrategy(promotion, rule, skuFilter);
        if (strategyResult.IsFailure)
        {
            return strategyResult.Error;
        }

        IPricingSpecification? spec = null;
        if (rule.MinimumBasketMinorUnits is > 0
            && rule.DiscountKind is not (PromotionDiscountKind.Threshold or PromotionDiscountKind.FreeShipping))
        {
            Result<Money> minBasket = Money.FromMinorUnits(rule.MinimumBasketMinorUnits.Value, rule.Currency);
            if (minBasket.IsFailure)
            {
                return minBasket.Error;
            }

            Result<MinimumBasketSpecification> specResult = MinimumBasketSpecification.Create(promotion.StoreId, minBasket.Value);
            if (specResult.IsFailure)
            {
                return specResult.Error;
            }

            spec = specResult.Value;
        }

        return PromotionCandidate.Create(
            promotion.Id.Value,
            promotion.StoreId,
            promotion.Name,
            promotion.Stage,
            promotion.StackingGroup,
            promotion.Priority,
            promotion.EffectiveWindow.Start,
            strategyResult.Value,
            spec,
            promotion.AllowsCouponStacking);
    }

    public static Result<CouponCandidate> ToCouponCandidate(Coupon coupon)
    {
        ArgumentNullException.ThrowIfNull(coupon);

        return coupon.DiscountKind == CouponDiscountKind.Percentage
            ? CouponCandidate.CreatePercentage(
                coupon.Id.Value,
                coupon.Code,
                coupon.StoreId,
                coupon.Percentage,
                coupon.MaxDiscount,
                coupon.MinimumBasket,
                isStackable: coupon.IsStackable,
                allowFlashSaleItems: coupon.AllowFlashSaleItems)
            : CouponCandidate.CreateFixedAmount(
                coupon.Id.Value,
                coupon.Code,
                coupon.StoreId,
                coupon.FixedAmount!,
                coupon.MinimumBasket,
                isStackable: coupon.IsStackable,
                allowFlashSaleItems: coupon.AllowFlashSaleItems);
    }

    private static Result<IDiscountStrategy> BuildStrategy(
        Promotion promotion,
        PromotionRule rule,
        HashSet<SkuId>? skuFilter)
    {
        switch (rule.DiscountKind)
        {
            case PromotionDiscountKind.Percentage:
                {
                    Money? maxDiscount = null;
                    if (rule.MaxDiscountMinorUnits.HasValue)
                    {
                        Result<Money> maxResult = Money.FromMinorUnits(rule.MaxDiscountMinorUnits.Value, rule.Currency);
                        if (maxResult.IsFailure)
                        {
                            return maxResult.Error;
                        }

                        maxDiscount = maxResult.Value;
                    }

                    Result<PercentageDiscount> pct = PercentageDiscount.Create(
                        promotion.StoreId,
                        rule.Percentage,
                        priceFloor: null,
                        maxDiscount,
                        skuFilter);
                    return pct.IsSuccess ? Result.Success<IDiscountStrategy>(pct.Value) : pct.Error;
                }

            case PromotionDiscountKind.FixedAmount:
                {
                    Result<Money> amount = Money.FromMinorUnits(rule.AmountMinorUnits ?? 0L, rule.Currency);
                    if (amount.IsFailure)
                    {
                        return amount.Error;
                    }

                    FixedDiscountMode mode = promotion.Stage == PromotionStage.Item
                        ? FixedDiscountMode.PerUnit
                        : FixedDiscountMode.PerOrder;
                    Result<FixedDiscount> fixedResult = FixedDiscount.Create(
                        promotion.StoreId,
                        amount.Value,
                        mode,
                        priceFloor: null,
                        skuFilter);
                    return fixedResult.IsSuccess ? Result.Success<IDiscountStrategy>(fixedResult.Value) : fixedResult.Error;
                }

            case PromotionDiscountKind.BuyXGetY:
                {
                    Result<BuyXGetYDiscount> bxgy = BuyXGetYDiscount.Create(
                        promotion.StoreId,
                        rule.BuyQuantity ?? 0,
                        rule.GetQuantity ?? 0,
                        rule.Percentage,
                        sameSkuOnly: false,
                        skuFilter);
                    return bxgy.IsSuccess ? Result.Success<IDiscountStrategy>(bxgy.Value) : bxgy.Error;
                }

            case PromotionDiscountKind.MultiBuy:
                {
                    if (rule.AmountMinorUnits is > 0)
                    {
                        Result<Money> groupPrice = Money.FromMinorUnits(rule.AmountMinorUnits.Value, rule.Currency);
                        if (groupPrice.IsFailure)
                        {
                            return groupPrice.Error;
                        }

                        Result<MultiBuyDiscount> multiBuy = MultiBuyDiscount.Create(
                            promotion.StoreId,
                            rule.BuyQuantity ?? 0,
                            groupPrice.Value,
                            skuFilter);
                        return multiBuy.IsSuccess ? Result.Success<IDiscountStrategy>(multiBuy.Value) : multiBuy.Error;
                    }

                    Result<BuyXGetYDiscount> fallback = BuyXGetYDiscount.Create(
                        promotion.StoreId,
                        rule.BuyQuantity ?? 0,
                        rule.GetQuantity ?? 0,
                        rule.Percentage,
                        sameSkuOnly: false,
                        skuFilter);
                    return fallback.IsSuccess ? Result.Success<IDiscountStrategy>(fallback.Value) : fallback.Error;
                }

            case PromotionDiscountKind.Threshold:
                {
                    Result<Money> minSubtotal = Money.FromMinorUnits(rule.MinimumBasketMinorUnits ?? 1L, rule.Currency);
                    if (minSubtotal.IsFailure)
                    {
                        return minSubtotal.Error;
                    }

                    Result<Money> amount = Money.FromMinorUnits(rule.AmountMinorUnits ?? 0L, rule.Currency);
                    if (amount.IsFailure)
                    {
                        return amount.Error;
                    }

                    Result<ThresholdDiscount> threshold = ThresholdDiscount.Create(
                        promotion.StoreId,
                        minSubtotal.Value,
                        amount.Value,
                        skuFilter);
                    return threshold.IsSuccess ? Result.Success<IDiscountStrategy>(threshold.Value) : threshold.Error;
                }

            case PromotionDiscountKind.FreeShipping:
                {
                    Result<Money> minSubtotal = Money.FromMinorUnits(rule.MinimumBasketMinorUnits ?? 0L, rule.Currency);
                    if (minSubtotal.IsFailure)
                    {
                        return minSubtotal.Error;
                    }

                    Money? maxSubsidy = null;
                    if (rule.AmountMinorUnits.HasValue)
                    {
                        Result<Money> maxResult = Money.FromMinorUnits(rule.AmountMinorUnits.Value, rule.Currency);
                        if (maxResult.IsFailure)
                        {
                            return maxResult.Error;
                        }

                        maxSubsidy = maxResult.Value;
                    }

                    Result<FreeShippingDiscount> freeShip = FreeShippingDiscount.Create(
                        promotion.StoreId,
                        minSubtotal.Value,
                        maxSubsidy);
                    return freeShip.IsSuccess ? Result.Success<IDiscountStrategy>(freeShip.Value) : freeShip.Error;
                }

            default:
                return PromotionErrors.InvalidPromotion;
        }
    }
}
