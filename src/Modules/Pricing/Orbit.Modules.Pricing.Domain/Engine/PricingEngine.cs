using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.PriceLists;

namespace Orbit.Modules.Pricing.Domain.Engine;

internal static class PricingEngine
{
    public static Result<PriceSnapshot> PriceCart(
        IReadOnlyList<CartLineInput> lines,
        IReadOnlyList<PriceList> priceLists,
        PricingPolicy policy,
        TimeProvider timeProvider) =>
        PriceCart(lines, priceLists, policy, timeProvider, promotions: null);

    public static Result<PriceSnapshot> PriceCart(
        IReadOnlyList<CartLineInput> lines,
        IReadOnlyList<PriceList> priceLists,
        PricingPolicy policy,
        TimeProvider timeProvider,
        PricingPromotionsRequest? promotions)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(priceLists);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (lines.Count == 0)
        {
            return PriceErrors.EmptyCart;
        }

        HashSet<SkuId> seenSkus = [];
        foreach (CartLineInput input in lines)
        {
            if (!seenSkus.Add(input.SkuId))
            {
                return PriceErrors.DuplicateSkuInCart;
            }

            if (Quantity.CreatePositive(input.Quantity).IsFailure)
            {
                return PriceErrors.InvalidQuantity;
            }
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Dictionary<SkuId, (PriceList List, PriceEntry Entry)> entryBySku = [];
        foreach (PriceList list in priceLists)
        {
            foreach (PriceEntry entry in list.Entries)
            {
                if (entry.IsEffectiveAt(now))
                {
                    entryBySku[entry.SkuId] = (list, entry);
                }
            }
        }

        List<ResolvedCartLine> resolvedLines = new(lines.Count);
        Dictionary<Guid, Money> shippingByStore = [];

        foreach (CartLineInput input in lines)
        {
            Quantity qty = Quantity.CreatePositive(input.Quantity).Value;
            if (!entryBySku.TryGetValue(input.SkuId, out (PriceList List, PriceEntry Entry) matched))
            {
                return PriceErrors.SkuNotFound;
            }

            if (!matched.Entry.IsPriced || matched.Entry.UnitPrice.MinorUnits <= 0)
            {
                return PriceErrors.SkuNotPriced;
            }

            if (matched.List.Currency != Currency.Egp || matched.Entry.UnitPrice.Currency != Currency.Egp)
            {
                return PriceErrors.UnsupportedCurrency;
            }

            Money effectiveUnitPrice = matched.Entry.UnitPrice;
            if (input.FlashSaleUnitPrice is not null)
            {
                if (!input.IsFlashSale || input.FlashSaleUnitPrice.MinorUnits <= 0 || input.FlashSaleUnitPrice.Currency != Currency.Egp)
                {
                    return PricingEngineErrors.InvalidFlashSalePrice;
                }

                effectiveUnitPrice = input.FlashSaleUnitPrice;
            }

            if (input.PriceFloor is not null && input.PriceFloor.Currency != Currency.Egp)
            {
                return PricingEngineErrors.InvalidPriceFloor;
            }

            Result<Money> grossResult = effectiveUnitPrice.Multiply(qty);
            if (grossResult.IsFailure)
            {
                return grossResult.Error;
            }

            resolvedLines.Add(new ResolvedCartLine(
                input.SkuId,
                matched.List.StoreId,
                matched.Entry.CategoryId,
                matched.Entry.SkuCode,
                qty,
                effectiveUnitPrice,
                grossResult.Value,
                matched.Entry.TaxRate,
                input.IsFlashSale,
                input.PriceFloor));

            shippingByStore.TryAdd(matched.List.StoreId, matched.List.FlatShippingFee);
        }

        StackingEvaluation? stacking = null;
        if (promotions is not null)
        {
            Result<StackingEvaluation> stackingResult = PricingStackingPipeline.Evaluate(
                resolvedLines,
                shippingByStore,
                Currency.Egp,
                now,
                promotions);

            if (stackingResult.IsFailure)
            {
                return stackingResult.Error;
            }

            stacking = stackingResult.Value;
        }

        List<PriceSnapshotLine> pricedLines = new(resolvedLines.Count);
        Money totalGross = Money.Zero(Currency.Egp);
        Money totalDiscount = Money.Zero(Currency.Egp);
        Money totalNet = Money.Zero(Currency.Egp);
        Money totalTax = Money.Zero(Currency.Egp);

        foreach (ResolvedCartLine line in resolvedLines)
        {
            long discountMinor = stacking is not null ? stacking.LineDiscounts[line.SkuId] : 0L;
            Result<Money> discountResult = Money.FromMinorUnits(discountMinor, Currency.Egp);
            if (discountResult.IsFailure)
            {
                return discountResult.Error;
            }

            Result<Money> netResult = line.GrossAmount.Subtract(discountResult.Value);
            if (netResult.IsFailure)
            {
                return netResult.Error;
            }

            Money discount = discountResult.Value;
            Money net = netResult.Value;
            long taxMinorUnits = line.TaxRate == 0m
                ? 0L
                : Money.RoundBankers(net.MinorUnits * line.TaxRate / (1m + line.TaxRate));
            Result<Money> taxResult = Money.FromMinorUnits(taxMinorUnits, Currency.Egp);
            if (taxResult.IsFailure)
            {
                return taxResult.Error;
            }

            Money tax = taxResult.Value;
            pricedLines.Add(new PriceSnapshotLine(
                line.SkuId,
                line.StoreId,
                line.SkuCode,
                line.Quantity,
                line.UnitPrice,
                line.GrossAmount,
                discount,
                net,
                line.TaxRate,
                tax,
                policy.DefaultCommissionRate,
                line.CategoryId));

            Result<Money> nextGross = totalGross.Add(line.GrossAmount);
            Result<Money> nextDiscount = totalDiscount.Add(discount);
            Result<Money> nextNet = totalNet.Add(net);
            Result<Money> nextTax = totalTax.Add(tax);
            if (nextGross.IsFailure || nextDiscount.IsFailure || nextNet.IsFailure || nextTax.IsFailure)
            {
                return nextGross.IsFailure ? nextGross.Error
                    : nextDiscount.IsFailure ? nextDiscount.Error
                    : nextNet.IsFailure ? nextNet.Error
                    : nextTax.Error;
            }

            totalGross = nextGross.Value;
            totalDiscount = nextDiscount.Value;
            totalNet = nextNet.Value;
            totalTax = nextTax.Value;
        }

        List<VendorShippingLine> vendorShippings = new(shippingByStore.Count);
        Money totalShipping = Money.Zero(Currency.Egp);
        Money totalShippingDiscount = Money.Zero(Currency.Egp);

        foreach (KeyValuePair<Guid, Money> pair in shippingByStore)
        {
            long shipDiscountMinor = stacking is not null ? stacking.ShippingDiscounts[pair.Key] : 0L;
            Result<Money> shipDiscountResult = Money.FromMinorUnits(shipDiscountMinor, Currency.Egp);
            if (shipDiscountResult.IsFailure)
            {
                return shipDiscountResult.Error;
            }

            Result<Money> netShippingResult = pair.Value.Subtract(shipDiscountResult.Value);
            if (netShippingResult.IsFailure)
            {
                return netShippingResult.Error;
            }

            vendorShippings.Add(new VendorShippingLine(pair.Key, netShippingResult.Value, pair.Value, shipDiscountResult.Value));
            Result<Money> nextShipping = totalShipping.Add(netShippingResult.Value);
            Result<Money> nextShippingDiscount = totalShippingDiscount.Add(shipDiscountResult.Value);
            if (nextShipping.IsFailure || nextShippingDiscount.IsFailure)
            {
                return nextShipping.IsFailure ? nextShipping.Error : nextShippingDiscount.Error;
            }

            totalShipping = nextShipping.Value;
            totalShippingDiscount = nextShippingDiscount.Value;
        }

        Result<Money> grandTotalResult = totalNet.Add(totalShipping);
        if (grandTotalResult.IsFailure)
        {
            return grandTotalResult.Error;
        }

        return Result.Success(new PriceSnapshot(
            PriceSnapshotId.New(timeProvider),
            now,
            Currency.Egp,
            pricedLines,
            vendorShippings,
            totalGross,
            totalDiscount,
            totalNet,
            totalTax,
            totalShipping,
            grandTotalResult.Value,
            stacking?.AppliedDiscounts ?? [],
            stacking?.ExcludedCouponLines ?? [],
            totalShippingDiscount));
    }
}
