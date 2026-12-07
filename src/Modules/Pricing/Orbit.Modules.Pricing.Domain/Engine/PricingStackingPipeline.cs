using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.Discounts;
using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Pricing.Domain.Specifications;

namespace Orbit.Modules.Pricing.Domain.Engine;

internal sealed record ResolvedCartLine(
    SkuId SkuId, Guid StoreId, Guid CategoryId, string SkuCode, Quantity Quantity,
    Money UnitPrice, Money GrossAmount, decimal TaxRate, bool IsFlashSale, Money? PriceFloor);

internal sealed record StackingEvaluation(
    IReadOnlyDictionary<SkuId, long> LineDiscounts,
    IReadOnlyDictionary<Guid, long> ShippingDiscounts,
    IReadOnlyList<AppliedDiscount> AppliedDiscounts,
    IReadOnlyList<CouponLineExclusion> ExcludedCouponLines);

internal static class PricingStackingPipeline
{
    public static Result<StackingEvaluation> Evaluate(
        IReadOnlyList<ResolvedCartLine> lines,
        IReadOnlyDictionary<Guid, Money> shippingByStore,
        Currency currency,
        DateTimeOffset evaluatedAt,
        PricingPromotionsRequest request)
    {
        IReadOnlyList<CouponCandidate> coupons = request.Coupons ?? [];
        if (coupons.Count > 1)
        {
            return PricingEngineErrors.MultipleCouponsNotAllowed;
        }

        PricingGuardrails guardrails = request.Guardrails ?? PricingGuardrails.Default;
        IReadOnlyList<PromotionCandidate> promotions = request.Promotions ?? [];
        Dictionary<SkuId, long> lineDiscounts = lines.ToDictionary(l => l.SkuId, _ => 0L);
        Dictionary<SkuId, ResolvedCartLine> bySku = lines.ToDictionary(l => l.SkuId);
        HashSet<SkuId> couponBlocked = [];
        List<MutableApplied> appliedGoods = [];
        List<CouponLineExclusion> exclusions = [];

        PricingContext baseContext = BuildContext(lines, null, shippingByStore, currency, evaluatedAt, request, guardrails.BlockedCategoryIds, useExactNetAsUnit: false);

        Result itemResult = ApplyItemPromotions(promotions, baseContext, bySku, lineDiscounts, couponBlocked, appliedGoods);
        if (itemResult.IsFailure)
        {
            return itemResult.Error;
        }

        Result basketResult = ApplyBasketPromotions(promotions, lines, lineDiscounts, shippingByStore, currency, evaluatedAt, request, guardrails.BlockedCategoryIds, bySku, couponBlocked, appliedGoods);
        if (basketResult.IsFailure)
        {
            return basketResult.Error;
        }

        if (coupons.Count == 1)
        {
            Result couponResult = ApplyCoupon(coupons[0], lines, lineDiscounts, shippingByStore, currency, evaluatedAt, request, guardrails.BlockedCategoryIds, couponBlocked, appliedGoods, exclusions);
            if (couponResult.IsFailure)
            {
                return couponResult.Error;
            }
        }

        EnforceGuardrailsAndReconcile(lines, guardrails, lineDiscounts, appliedGoods);

        Dictionary<Guid, long> shippingDiscounts = shippingByStore.Keys.ToDictionary(k => k, _ => 0L);
        List<AppliedDiscount> finalized = [];
        foreach (MutableApplied item in appliedGoods)
        {
            Result<AppliedDiscount> built = item.ToAppliedDiscount(currency);
            if (built.IsFailure)
            {
                return built.Error;
            }

            if (built.Value.LineAllocations.Count > 0)
            {
                finalized.Add(built.Value);
            }
        }

        Result shippingResult = ApplyShippingPromotions(promotions, lines, lineDiscounts, shippingByStore, currency, evaluatedAt, request, shippingDiscounts, finalized);
        if (shippingResult.IsFailure)
        {
            return shippingResult.Error;
        }

        return Result.Success(new StackingEvaluation(lineDiscounts, shippingDiscounts, finalized, exclusions));
    }

    private static Result ApplyItemPromotions(
        IReadOnlyList<PromotionCandidate> promotions, PricingContext baseContext,
        Dictionary<SkuId, ResolvedCartLine> bySku, Dictionary<SkuId, long> lineDiscounts,
        HashSet<SkuId> couponBlocked, List<MutableApplied> appliedGoods)
    {
        Dictionary<SkuId, (PromotionCandidate Promo, long Amount)> bestBySku = [];
        List<PromotionCandidate> stackables = [];

        foreach (PromotionCandidate promo in promotions.Where(static p => p.Stage == PromotionStage.Item))
        {
            if (promo.Specification is not null && !promo.Specification.IsSatisfiedBy(baseContext))
            {
                continue;
            }

            if (promo.StackingGroup == PromotionStackingGroup.Stackable)
            {
                stackables.Add(promo);
                continue;
            }

            Result<DiscountOutcome> outcome = promo.Strategy.Calculate(baseContext);
            if (outcome.IsFailure)
            {
                return outcome.Error;
            }

            foreach (LineDiscountAllocation alloc in outcome.Value.LineAllocations)
            {
                if (alloc.DiscountAmount.MinorUnits <= 0)
                {
                    continue;
                }

                if (!bestBySku.TryGetValue(alloc.SkuId, out (PromotionCandidate Promo, long Amount) current)
                    || IsBetter(alloc.DiscountAmount.MinorUnits, promo, current.Amount, current.Promo))
                {
                    bestBySku[alloc.SkuId] = (promo, alloc.DiscountAmount.MinorUnits);
                }
            }
        }

        foreach (IGrouping<Guid, KeyValuePair<SkuId, (PromotionCandidate Promo, long Amount)>> group in bestBySku
            .GroupBy(static kv => kv.Value.Promo.PromotionId)
            .OrderByDescending(static g => g.First().Value.Promo.Priority)
            .ThenBy(static g => g.First().Value.Promo.StartsAt)
            .ThenBy(static g => g.Key))
        {
            PromotionCandidate promo = group.First().Value.Promo;
            MutableApplied entry = MutableApplied.ForPromotion(promo);
            foreach (KeyValuePair<SkuId, (PromotionCandidate Promo, long Amount)> kv in group)
            {
                ApplyLineAmount(kv.Key, kv.Value.Amount, bySku, lineDiscounts, entry, promo.AllowsCouponStacking, couponBlocked);
            }

            if (entry.HasLines)
            {
                appliedGoods.Add(entry);
            }
        }

        foreach (PromotionCandidate promo in OrderDeterministic(stackables))
        {
            Result<DiscountOutcome> outcome = promo.Strategy.Calculate(baseContext);
            if (outcome.IsFailure)
            {
                return outcome.Error;
            }

            MutableApplied entry = MutableApplied.ForPromotion(promo);
            foreach (LineDiscountAllocation alloc in outcome.Value.LineAllocations)
            {
                ApplyLineAmount(alloc.SkuId, alloc.DiscountAmount.MinorUnits, bySku, lineDiscounts, entry, promo.AllowsCouponStacking, couponBlocked);
            }

            if (entry.HasLines)
            {
                appliedGoods.Add(entry);
            }
        }

        return Result.Success();
    }

    private static Result ApplyBasketPromotions(
        IReadOnlyList<PromotionCandidate> promotions, IReadOnlyList<ResolvedCartLine> lines,
        Dictionary<SkuId, long> lineDiscounts, IReadOnlyDictionary<Guid, Money> shippingByStore,
        Currency currency, DateTimeOffset evaluatedAt, PricingPromotionsRequest request,
        IReadOnlySet<Guid>? blockedCategories, Dictionary<SkuId, ResolvedCartLine> bySku,
        HashSet<SkuId> couponBlocked, List<MutableApplied> appliedGoods)
    {
        PricingContext context = BuildContext(lines, lineDiscounts, shippingByStore, currency, evaluatedAt, request, blockedCategories, useExactNetAsUnit: false);
        Dictionary<Guid, (PromotionCandidate Promo, DiscountOutcome Outcome)> bestByStore = [];
        List<PromotionCandidate> stackables = [];

        foreach (PromotionCandidate promo in promotions.Where(static p => p.Stage == PromotionStage.Basket))
        {
            if (promo.Specification is not null && !promo.Specification.IsSatisfiedBy(context))
            {
                continue;
            }

            if (promo.StackingGroup == PromotionStackingGroup.Stackable)
            {
                stackables.Add(promo);
                continue;
            }

            Result<DiscountOutcome> outcome = promo.Strategy.Calculate(context);
            if (outcome.IsFailure)
            {
                return outcome.Error;
            }

            long benefit = outcome.Value.TotalGoodsDiscount.MinorUnits;
            if (benefit <= 0)
            {
                continue;
            }

            if (!bestByStore.TryGetValue(promo.StoreId, out (PromotionCandidate Promo, DiscountOutcome Outcome) current)
                || IsBetter(benefit, promo, current.Outcome.TotalGoodsDiscount.MinorUnits, current.Promo))
            {
                bestByStore[promo.StoreId] = (promo, outcome.Value);
            }
        }

        foreach ((PromotionCandidate promo, DiscountOutcome outcome) in bestByStore.Values)
        {
            MutableApplied entry = MutableApplied.ForPromotion(promo);
            foreach (LineDiscountAllocation alloc in outcome.LineAllocations)
            {
                ApplyLineAmount(alloc.SkuId, alloc.DiscountAmount.MinorUnits, bySku, lineDiscounts, entry, promo.AllowsCouponStacking, couponBlocked);
            }

            if (entry.HasLines)
            {
                appliedGoods.Add(entry);
            }
        }

        foreach (PromotionCandidate promo in OrderDeterministic(stackables))
        {
            PricingContext currentContext = BuildContext(lines, lineDiscounts, shippingByStore, currency, evaluatedAt, request, blockedCategories, useExactNetAsUnit: false);
            if (promo.Specification is not null && !promo.Specification.IsSatisfiedBy(currentContext))
            {
                continue;
            }

            Result<DiscountOutcome> outcome = promo.Strategy.Calculate(currentContext);
            if (outcome.IsFailure)
            {
                return outcome.Error;
            }

            MutableApplied entry = MutableApplied.ForPromotion(promo);
            foreach (LineDiscountAllocation alloc in outcome.Value.LineAllocations)
            {
                ApplyLineAmount(alloc.SkuId, alloc.DiscountAmount.MinorUnits, bySku, lineDiscounts, entry, promo.AllowsCouponStacking, couponBlocked);
            }

            if (entry.HasLines)
            {
                appliedGoods.Add(entry);
            }
        }

        return Result.Success();
    }

    private static Result ApplyCoupon(
        CouponCandidate coupon, IReadOnlyList<ResolvedCartLine> lines, Dictionary<SkuId, long> lineDiscounts,
        IReadOnlyDictionary<Guid, Money> shippingByStore, Currency currency, DateTimeOffset evaluatedAt,
        PricingPromotionsRequest request, IReadOnlySet<Guid>? blockedCategories, HashSet<SkuId> couponBlocked,
        List<MutableApplied> appliedGoods, List<CouponLineExclusion> exclusions)
    {
        if ((coupon.FixedAmount is not null && coupon.FixedAmount.Currency != currency)
            || (coupon.MaxDiscount is not null && coupon.MaxDiscount.Currency != currency)
            || (coupon.MinimumBasket is not null && coupon.MinimumBasket.Currency != currency))
        {
            return DiscountErrors.CurrencyMismatch;
        }

        if (coupon.Specification is not null)
        {
            PricingContext specContext = BuildContext(lines, lineDiscounts, shippingByStore, currency, evaluatedAt, request, blockedCategories, useExactNetAsUnit: true);
            Result specResult = coupon.Specification.Evaluate(specContext);
            if (specResult.IsFailure)
            {
                return specResult.Error;
            }
        }

        List<ResolvedCartLine> inScope = [];
        foreach (ResolvedCartLine line in lines)
        {
            if (line.StoreId != coupon.StoreId
                || (blockedCategories is not null && blockedCategories.Contains(line.CategoryId))
                || (coupon.SkuFilter is not null && !coupon.SkuFilter.Contains(line.SkuId))
                || (coupon.CategoryFilter is not null && !coupon.CategoryFilter.Contains(line.CategoryId)))
            {
                continue;
            }

            inScope.Add(line);
        }

        if (inScope.Count == 0)
        {
            return PricingEngineErrors.CouponNoEligibleItems;
        }

        List<ResolvedCartLine> nonFlash = [];
        foreach (ResolvedCartLine line in inScope)
        {
            if (line.IsFlashSale && !coupon.AllowFlashSaleItems)
            {
                exclusions.Add(new CouponLineExclusion(line.SkuId, PricingEngineErrors.CouponNotAllowedOnFlashSale));
            }
            else
            {
                nonFlash.Add(line);
            }
        }

        if (nonFlash.Count == 0)
        {
            return PricingEngineErrors.CouponNotAllowedOnFlashSale;
        }

        List<ResolvedCartLine> eligible = [];
        foreach (ResolvedCartLine line in nonFlash)
        {
            if (couponBlocked.Contains(line.SkuId) || (!coupon.IsStackable && lineDiscounts[line.SkuId] > 0))
            {
                exclusions.Add(new CouponLineExclusion(line.SkuId, PricingEngineErrors.CouponStackingNotAllowed));
            }
            else
            {
                eligible.Add(line);
            }
        }

        if (eligible.Count == 0)
        {
            return PricingEngineErrors.CouponStackingNotAllowed;
        }

        long[] weights = new long[eligible.Count];
        long eligibleSubtotal = 0;
        for (int i = 0; i < eligible.Count; i++)
        {
            long remaining = eligible[i].GrossAmount.MinorUnits - lineDiscounts[eligible[i].SkuId];
            weights[i] = remaining;
            eligibleSubtotal += remaining;
        }

        if (coupon.MinimumBasket is not null && eligibleSubtotal < coupon.MinimumBasket.MinorUnits)
        {
            return PricingEngineErrors.CouponMinimumBasketNotMet;
        }

        long rawDiscount = coupon.DiscountKind == CouponDiscountKind.Percentage
            ? Money.RoundBankers(eligibleSubtotal * (coupon.Percentage / 100m))
            : coupon.FixedAmount!.MinorUnits;
        if (coupon.MaxDiscount is not null)
        {
            rawDiscount = Math.Min(rawDiscount, coupon.MaxDiscount.MinorUnits);
        }

        long effectiveDiscount = Math.Min(rawDiscount, eligibleSubtotal);
        if (effectiveDiscount <= 0)
        {
            return Result.Success();
        }

        Result<Money> couponMoney = Money.FromMinorUnits(effectiveDiscount, currency);
        if (couponMoney.IsFailure)
        {
            return couponMoney.Error;
        }

        Result<IReadOnlyList<Money>> allocated = couponMoney.Value.AllocateProRata(weights);
        if (allocated.IsFailure)
        {
            return allocated.Error;
        }

        MutableApplied couponApplied = MutableApplied.ForCoupon(coupon);
        for (int i = 0; i < eligible.Count; i++)
        {
            long share = allocated.Value[i].MinorUnits;
            if (share <= 0)
            {
                continue;
            }

            SkuId skuId = eligible[i].SkuId;
            lineDiscounts[skuId] += share;
            couponApplied.Add(skuId, share);
        }

        if (couponApplied.HasLines)
        {
            appliedGoods.Add(couponApplied);
        }

        return Result.Success();
    }

    private static void EnforceGuardrailsAndReconcile(
        IReadOnlyList<ResolvedCartLine> lines, PricingGuardrails guardrails,
        Dictionary<SkuId, long> lineDiscounts, List<MutableApplied> appliedGoods)
    {
        foreach (ResolvedCartLine line in lines)
        {
            long gross = line.GrossAmount.MinorUnits;
            long maxAllowed = guardrails.BlockedCategoryIds is not null && guardrails.BlockedCategoryIds.Contains(line.CategoryId)
                ? 0L
                : gross;

            if (maxAllowed > 0 && line.PriceFloor is not null)
            {
                long floorTotal = line.PriceFloor.MinorUnits * line.Quantity.Value;
                maxAllowed = Math.Min(maxAllowed, Math.Max(0L, gross - floorTotal));
            }

            if (maxAllowed > 0 && guardrails.MaxDiscountPercentage is { } maxPct)
            {
                long pctCap = (long)(gross * maxPct / 100m);
                maxAllowed = Math.Min(maxAllowed, pctCap);
            }

            long current = lineDiscounts[line.SkuId];
            if (current <= maxAllowed)
            {
                continue;
            }

            long excess = current - maxAllowed;
            lineDiscounts[line.SkuId] = maxAllowed;
            for (int i = appliedGoods.Count - 1; i >= 0 && excess > 0; i--)
            {
                excess -= appliedGoods[i].Trim(line.SkuId, excess);
            }
        }
    }

    private static Result ApplyShippingPromotions(
        IReadOnlyList<PromotionCandidate> promotions, IReadOnlyList<ResolvedCartLine> lines,
        Dictionary<SkuId, long> lineDiscounts, IReadOnlyDictionary<Guid, Money> shippingByStore,
        Currency currency, DateTimeOffset evaluatedAt, PricingPromotionsRequest request,
        Dictionary<Guid, long> shippingDiscounts, List<AppliedDiscount> finalized)
    {
        PricingContext context = BuildContext(lines, lineDiscounts, shippingByStore, currency, evaluatedAt, request, null, useExactNetAsUnit: true);
        Dictionary<Guid, (PromotionCandidate Promo, long Amount)> bestByStore = [];
        List<PromotionCandidate> stackables = [];

        foreach (PromotionCandidate promo in promotions.Where(static p => p.Stage == PromotionStage.Shipping))
        {
            if (promo.Specification is not null && !promo.Specification.IsSatisfiedBy(context))
            {
                continue;
            }

            if (promo.StackingGroup == PromotionStackingGroup.Stackable)
            {
                stackables.Add(promo);
                continue;
            }

            Result<DiscountOutcome> outcome = promo.Strategy.Calculate(context);
            if (outcome.IsFailure)
            {
                return outcome.Error;
            }

            long benefit = outcome.Value.ShippingDiscount.MinorUnits;
            if (benefit > 0 && (!bestByStore.TryGetValue(promo.StoreId, out (PromotionCandidate Promo, long Amount) current)
                || IsBetter(benefit, promo, current.Amount, current.Promo)))
            {
                bestByStore[promo.StoreId] = (promo, benefit);
            }
        }

        foreach ((PromotionCandidate promo, long amount) in bestByStore.Values)
        {
            Result added = RecordShippingDiscount(promo, amount, shippingByStore, shippingDiscounts, currency, finalized);
            if (added.IsFailure)
            {
                return added.Error;
            }
        }

        foreach (PromotionCandidate promo in OrderDeterministic(stackables))
        {
            Result<DiscountOutcome> outcome = promo.Strategy.Calculate(context);
            if (outcome.IsFailure)
            {
                return outcome.Error;
            }

            Result added = RecordShippingDiscount(promo, outcome.Value.ShippingDiscount.MinorUnits, shippingByStore, shippingDiscounts, currency, finalized);
            if (added.IsFailure)
            {
                return added.Error;
            }
        }

        return Result.Success();
    }

    private static Result RecordShippingDiscount(
        PromotionCandidate promo, long amount, IReadOnlyDictionary<Guid, Money> shippingByStore,
        Dictionary<Guid, long> shippingDiscounts, Currency currency, List<AppliedDiscount> finalized)
    {
        if (amount <= 0 || !shippingByStore.TryGetValue(promo.StoreId, out Money? fee))
        {
            return Result.Success();
        }

        long remaining = fee.MinorUnits - shippingDiscounts[promo.StoreId];
        long applied = Math.Min(amount, remaining);
        if (applied <= 0)
        {
            return Result.Success();
        }

        Result<Money> shippingMoney = Money.FromMinorUnits(applied, currency);
        if (shippingMoney.IsFailure)
        {
            return shippingMoney.Error;
        }

        shippingDiscounts[promo.StoreId] += applied;
        finalized.Add(new AppliedDiscount(
            promo.PromotionId, promo.StoreId, promo.Name, AppliedDiscountSource.Promotion, PromotionStage.Shipping,
            Money.Zero(currency), shippingMoney.Value, [], DiscountFunding.Vendor));
        return Result.Success();
    }

    private static void ApplyLineAmount(
        SkuId skuId, long amount, Dictionary<SkuId, ResolvedCartLine> bySku, Dictionary<SkuId, long> lineDiscounts,
        MutableApplied entry, bool allowsCouponStacking, HashSet<SkuId> couponBlocked)
    {
        if (amount <= 0 || !bySku.TryGetValue(skuId, out ResolvedCartLine? line))
        {
            return;
        }

        long remaining = line.GrossAmount.MinorUnits - lineDiscounts[skuId];
        long applied = Math.Min(amount, remaining);
        if (applied <= 0)
        {
            return;
        }

        lineDiscounts[skuId] += applied;
        entry.Add(skuId, applied);
        if (!allowsCouponStacking)
        {
            couponBlocked.Add(skuId);
        }
    }

    private static PricingContext BuildContext(
        IReadOnlyList<ResolvedCartLine> lines, Dictionary<SkuId, long>? lineDiscounts,
        IReadOnlyDictionary<Guid, Money> shippingByStore, Currency currency, DateTimeOffset evaluatedAt,
        PricingPromotionsRequest request, IReadOnlySet<Guid>? blockedCategories, bool useExactNetAsUnit)
    {
        List<PricingLine> pricingLines = new(lines.Count);
        foreach (ResolvedCartLine line in lines)
        {
            if (blockedCategories is not null && blockedCategories.Contains(line.CategoryId))
            {
                continue;
            }

            if (lineDiscounts is null)
            {
                pricingLines.Add(new PricingLine(line.SkuId, line.StoreId, line.CategoryId, line.Quantity, line.UnitPrice, line.IsFlashSale));
                continue;
            }

            long remaining = Math.Max(0L, line.GrossAmount.MinorUnits - lineDiscounts[line.SkuId]);
            if (useExactNetAsUnit)
            {
                pricingLines.Add(new PricingLine(line.SkuId, line.StoreId, line.CategoryId, Quantity.CreatePositive(1).Value, Money.FromMinorUnits(remaining, currency).Value, line.IsFlashSale));
            }
            else
            {
                long effectiveUnit = remaining / line.Quantity.Value;
                pricingLines.Add(new PricingLine(line.SkuId, line.StoreId, line.CategoryId, line.Quantity, Money.FromMinorUnits(effectiveUnit, currency).Value, line.IsFlashSale));
            }
        }

        return new PricingContext(evaluatedAt, currency, pricingLines, request.IsFirstOrder, request.BuyerSegments, shippingByStore);
    }

    private static bool IsBetter(long candidateBenefit, PromotionCandidate candidate, long currentBenefit, PromotionCandidate current) =>
        candidateBenefit != currentBenefit
            ? candidateBenefit > currentBenefit
            : candidate.Priority != current.Priority
                ? candidate.Priority > current.Priority
                : candidate.StartsAt != current.StartsAt
                    ? candidate.StartsAt < current.StartsAt
                    : candidate.PromotionId.CompareTo(current.PromotionId) < 0;

    private static IEnumerable<PromotionCandidate> OrderDeterministic(List<PromotionCandidate> candidates) =>
        candidates.OrderByDescending(static p => p.Priority).ThenBy(static p => p.StartsAt).ThenBy(static p => p.PromotionId);

    private sealed class MutableApplied(Guid sourceId, Guid storeId, string nameOrCode, AppliedDiscountSource source, PromotionStage? stage)
    {
        private readonly Dictionary<SkuId, long> _bySku = [];
        private readonly List<SkuId> _order = [];

        public bool HasLines => _order.Count > 0;

        public static MutableApplied ForPromotion(PromotionCandidate promo) =>
            new(promo.PromotionId, promo.StoreId, promo.Name, AppliedDiscountSource.Promotion, promo.Stage);

        public static MutableApplied ForCoupon(CouponCandidate coupon) =>
            new(coupon.CouponId, coupon.StoreId, coupon.Code, AppliedDiscountSource.Coupon, null);

        public void Add(SkuId skuId, long amount)
        {
            if (_bySku.TryGetValue(skuId, out long existing))
            {
                _bySku[skuId] = existing + amount;
            }
            else
            {
                _bySku[skuId] = amount;
                _order.Add(skuId);
            }
        }

        public long Trim(SkuId skuId, long maxTrim)
        {
            if (!_bySku.TryGetValue(skuId, out long existing) || existing <= 0)
            {
                return 0;
            }

            long trimmed = Math.Min(existing, maxTrim);
            _bySku[skuId] = existing - trimmed;
            return trimmed;
        }

        public Result<AppliedDiscount> ToAppliedDiscount(Currency currency)
        {
            List<LineDiscountAllocation> allocations = [];
            long total = 0;
            foreach (SkuId skuId in _order)
            {
                long minor = _bySku[skuId];
                if (minor <= 0)
                {
                    continue;
                }

                Result<Money> money = Money.FromMinorUnits(minor, currency);
                if (money.IsFailure)
                {
                    return money.Error;
                }

                allocations.Add(new LineDiscountAllocation(skuId, money.Value));
                total += minor;
            }

            Result<Money> totalMoney = Money.FromMinorUnits(total, currency);
            return totalMoney.IsFailure
                ? totalMoney.Error
                : Result.Success(new AppliedDiscount(
                    sourceId, storeId, nameOrCode, source, stage,
                    totalMoney.Value, Money.Zero(currency), allocations, DiscountFunding.Vendor));
        }
    }
}
