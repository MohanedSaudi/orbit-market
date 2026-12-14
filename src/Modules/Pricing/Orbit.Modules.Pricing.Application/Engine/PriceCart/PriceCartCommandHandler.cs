using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Domain.Coupons;
using Orbit.Modules.Pricing.Domain.Engine;
using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Pricing.Domain.Promotions;

namespace Orbit.Modules.Pricing.Application.Engine.PriceCart;

internal sealed class PriceCartCommandHandler(
    IPriceListRepository priceListRepository,
    PricingPolicyOptions policyOptions,
    TimeProvider timeProvider,
    ILogger<PriceCartCommandHandler> logger,
    ICouponRepository? couponRepository = null,
    IPromotionRepository? promotionRepository = null) : ICommandHandler<PriceCartCommand, PriceSnapshotDto>
{
    public async Task<Result<PriceSnapshotDto>> HandleAsync(
        PriceCartCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = PricingTelemetry.ActivitySource.StartActivity("pricing.price_cart");
        activity?.SetTag("orbit.pricing.line_count", request.Lines.Count);
        if (!string.IsNullOrWhiteSpace(request.CouponCode))
        {
            activity?.SetTag("orbit.pricing.has_coupon", true);
        }

        Result<PricingPolicy> policyResult = PricingPolicy.Create(
            policyOptions.DefaultTaxRate,
            policyOptions.DefaultCommissionRate);
        if (policyResult.IsFailure)
        {
            return Result.Failure<PriceSnapshotDto>(policyResult.Error);
        }

        List<CartLineInput> inputs = new(request.Lines.Count);
        List<SkuId> skuIds = new(request.Lines.Count);
        foreach (PriceCartLineRequestDto line in request.Lines)
        {
            if (line.SkuId == Guid.Empty)
            {
                return Result.Failure<PriceSnapshotDto>(PriceErrors.SkuNotFound);
            }

            SkuId skuId = SkuId.From(line.SkuId);
            inputs.Add(new CartLineInput(skuId, line.Quantity));
            skuIds.Add(skuId);
        }

        IReadOnlyList<PriceList> priceLists = await priceListRepository
            .GetBySkuIdsAsync(skuIds, cancellationToken)
            .ConfigureAwait(false);

        Result<PricingPromotionsRequest?> promotionsRequestResult = await BuildPromotionsRequestAsync(
            request,
            priceLists,
            cancellationToken).ConfigureAwait(false);
        if (promotionsRequestResult.IsFailure)
        {
            RecordFailure(promotionsRequestResult.Error);
            return Result.Failure<PriceSnapshotDto>(promotionsRequestResult.Error);
        }

        Result<PriceSnapshot> snapshotResult = PricingEngine.PriceCart(
            inputs,
            priceLists,
            policyResult.Value,
            timeProvider,
            promotionsRequestResult.Value);

        if (snapshotResult.IsFailure)
        {
            RecordFailure(snapshotResult.Error);
            return Result.Failure<PriceSnapshotDto>(snapshotResult.Error);
        }

        PriceSnapshot snapshot = snapshotResult.Value;
        PricingTelemetry.CartsPriced.Add(1, new KeyValuePair<string, object?>("outcome", "success"));
        PricingTelemetry.CartPriced(
            logger,
            snapshot.Id.Value,
            snapshot.Lines.Count,
            snapshot.TotalNet.MinorUnits,
            snapshot.TotalTax.MinorUnits,
            snapshot.TotalShipping.MinorUnits,
            snapshot.GrandTotal.MinorUnits);

        return Result.Success(ToDto(snapshot));
    }

    private async Task<Result<PricingPromotionsRequest?>> BuildPromotionsRequestAsync(
        PriceCartCommand request,
        IReadOnlyList<PriceList> priceLists,
        CancellationToken cancellationToken)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        Guid[] storeIds = [.. priceLists.Select(static pl => pl.StoreId).Distinct()];

        List<PromotionCandidate> promotionCandidates = [];
        if (promotionRepository is not null && storeIds.Length > 0)
        {
            IReadOnlyList<Promotion> activePromotions = await promotionRepository
                .GetActiveByStoreIdsAsync(storeIds, now, cancellationToken)
                .ConfigureAwait(false);

            foreach (Promotion promotion in activePromotions)
            {
                if (!promotion.IsActive || promotion.ExpiredAt.HasValue || !promotion.IsEffectiveAt(now))
                {
                    continue;
                }

                if (promotion.Budget.TotalBudgetMinorUnits.HasValue
                    && promotion.Budget.SpentBudgetMinorUnits >= promotion.Budget.TotalBudgetMinorUnits.Value)
                {
                    continue;
                }

                Result<PromotionCandidate> mapped = PricingCandidateMapper.ToPromotionCandidate(promotion);
                if (mapped.IsSuccess)
                {
                    promotionCandidates.Add(mapped.Value);
                }
            }
        }

        List<CouponCandidate> couponCandidates = [];
        if (!string.IsNullOrWhiteSpace(request.CouponCode))
        {
            Result<CouponCandidate> couponResult = await ResolveCouponAsync(
                request.CouponCode,
                storeIds,
                now,
                cancellationToken).ConfigureAwait(false);
            if (couponResult.IsFailure)
            {
                return Result.Failure<PricingPromotionsRequest?>(couponResult.Error);
            }

            couponCandidates.Add(couponResult.Value);
        }

        if (promotionCandidates.Count == 0 && couponCandidates.Count == 0)
        {
            return Result.Success<PricingPromotionsRequest?>(null);
        }

        return Result.Success<PricingPromotionsRequest?>(new PricingPromotionsRequest(
            Promotions: promotionCandidates,
            Coupons: couponCandidates,
            Guardrails: PricingGuardrails.Default));
    }

    private async Task<Result<CouponCandidate>> ResolveCouponAsync(
        string rawCode,
        Guid[] storeIds,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        string normalizedCode = rawCode.Trim().ToUpperInvariant();
        if (normalizedCode.Length == 0 || normalizedCode.Length > Coupon.MaxCodeLength)
        {
            return Result.Failure<CouponCandidate>(CouponErrors.InvalidCode);
        }

        if (couponRepository is null || storeIds.Length == 0)
        {
            return Result.Failure<CouponCandidate>(CouponErrors.NotFound);
        }

        List<Coupon> matchedCoupons = [];
        foreach (Guid storeId in storeIds)
        {
            Coupon? candidate = await couponRepository
                .GetByCodeAsync(storeId, normalizedCode, cancellationToken)
                .ConfigureAwait(false);
            if (candidate is not null)
            {
                matchedCoupons.Add(candidate);
            }
        }

        if (matchedCoupons.Count == 0)
        {
            return Result.Failure<CouponCandidate>(CouponErrors.NotFound);
        }

        Coupon selected;
        if (matchedCoupons.Count == 1)
        {
            selected = matchedCoupons[0];
        }
        else
        {
            List<Coupon> activeEffective =
            [
                .. matchedCoupons.Where(c => c.IsActive && c.IsEffectiveAt(now)),
            ];
            if (activeEffective.Count > 1)
            {
                return Result.Failure<CouponCandidate>(PricingEngineErrors.MultipleCouponsNotAllowed);
            }

            selected = activeEffective.Count == 1 ? activeEffective[0] : matchedCoupons[0];
        }

        if (!selected.IsActive)
        {
            return Result.Failure<CouponCandidate>(CouponErrors.Inactive);
        }

        if (!selected.IsEffectiveAt(now))
        {
            return Result.Failure<CouponCandidate>(CouponErrors.NotInEffectiveWindow);
        }

        if (selected.Cap.GlobalCap.HasValue && selected.UsedCount >= selected.Cap.GlobalCap.Value)
        {
            return Result.Failure<CouponCandidate>(CouponErrors.Exhausted);
        }

        return PricingCandidateMapper.ToCouponCandidate(selected);
    }

    private void RecordFailure(Error error)
    {
        PricingTelemetry.CartsPriced.Add(
            1,
            new KeyValuePair<string, object?>("outcome", "failure"),
            new KeyValuePair<string, object?>("error_code", error.Code));
        PricingTelemetry.CartPricingFailed(logger, error.Code, error.Description);
    }

    private static PriceSnapshotDto ToDto(PriceSnapshot snapshot)
    {
        IReadOnlyList<AppliedDiscount> applied = snapshot.AppliedDiscounts ?? [];
        AppliedDiscount? couponDiscount = applied.FirstOrDefault(static d => d.Source == AppliedDiscountSource.Coupon);
        List<AppliedPromotionDiscountDto> appliedPromotions =
        [
            .. applied
                .Where(static d => d.Source == AppliedDiscountSource.Promotion)
                .Select(d => new AppliedPromotionDiscountDto(
                    d.SourceId,
                    d.StoreId,
                    d.NameOrCode,
                    d.TotalGoodsDiscount.MinorUnits + d.ShippingDiscount.MinorUnits,
                    snapshot.Currency.Code))
                .Where(static p => p.DiscountAmountMinorUnits > 0),
        ];

        return new PriceSnapshotDto(
            snapshot.Id.Value,
            snapshot.PricedAt,
            snapshot.Currency.Code,
            [
                .. snapshot.Lines.Select(static line => new PriceSnapshotLineDto(
                    line.SkuId.Value,
                    line.StoreId,
                    line.SkuCode,
                    line.Quantity.Value,
                    line.UnitPrice.MinorUnits,
                    line.GrossAmount.MinorUnits,
                    line.DiscountAmount.MinorUnits,
                    line.NetAmount.MinorUnits,
                    line.TaxRate,
                    line.TaxAmount.MinorUnits,
                    line.CommissionRate,
                    line.UnitPrice.Currency.Code,
                    line.CategoryId)),
            ],
            [
                .. snapshot.VendorShippings.Select(static shipping => new VendorShippingBreakdownDto(
                    shipping.StoreId,
                    shipping.ShippingAmount.MinorUnits,
                    shipping.ShippingAmount.Currency.Code)),
            ],
            snapshot.TotalGross.MinorUnits,
            snapshot.TotalDiscount.MinorUnits,
            snapshot.TotalNet.MinorUnits,
            snapshot.TotalTax.MinorUnits,
            snapshot.TotalShipping.MinorUnits,
            snapshot.GrandTotal.MinorUnits,
            AppliedCouponId: couponDiscount?.SourceId,
            AppliedCouponCode: couponDiscount?.NameOrCode,
            AppliedCouponDiscountMinorUnits: couponDiscount?.TotalGoodsDiscount.MinorUnits ?? 0L,
            AppliedPromotions: appliedPromotions.Count == 0 ? null : appliedPromotions);
    }
}
