using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.PriceLists;

namespace Orbit.Modules.Pricing.Domain.Engine;

internal static class PricingEngine
{
    public static Result<PriceSnapshot> PriceCart(
        IReadOnlyList<CartLineInput> lines,
        IReadOnlyList<PriceList> priceLists,
        PricingPolicy policy,
        TimeProvider timeProvider)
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

        List<PriceSnapshotLine> pricedLines = new(lines.Count);
        Dictionary<Guid, Money> shippingByStore = [];

        Money totalGross = Money.Zero(Currency.Egp);
        Money totalDiscount = Money.Zero(Currency.Egp);
        Money totalNet = Money.Zero(Currency.Egp);
        Money totalTax = Money.Zero(Currency.Egp);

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

            Result<Money> grossResult = matched.Entry.UnitPrice.Multiply(qty);
            if (grossResult.IsFailure)
            {
                return grossResult.Error;
            }

            Money gross = grossResult.Value;
            Money discount = Money.Zero(Currency.Egp);
            Money net = gross;

            long taxMinorUnits = matched.Entry.TaxRate == 0m
                ? 0L
                : Money.RoundBankers(net.MinorUnits * matched.Entry.TaxRate / (1m + matched.Entry.TaxRate));
            Result<Money> taxResult = Money.FromMinorUnits(taxMinorUnits, Currency.Egp);
            if (taxResult.IsFailure)
            {
                return taxResult.Error;
            }

            Money tax = taxResult.Value;
            pricedLines.Add(new PriceSnapshotLine(
                input.SkuId,
                matched.List.StoreId,
                matched.Entry.SkuCode,
                qty,
                matched.Entry.UnitPrice,
                gross,
                discount,
                net,
                matched.Entry.TaxRate,
                tax,
                policy.DefaultCommissionRate));

            shippingByStore.TryAdd(matched.List.StoreId, matched.List.FlatShippingFee);

            Result<Money> nextGross = totalGross.Add(gross);
            if (nextGross.IsFailure)
            {
                return nextGross.Error;
            }

            Result<Money> nextNet = totalNet.Add(net);
            if (nextNet.IsFailure)
            {
                return nextNet.Error;
            }

            Result<Money> nextTax = totalTax.Add(tax);
            if (nextTax.IsFailure)
            {
                return nextTax.Error;
            }

            totalGross = nextGross.Value;
            totalNet = nextNet.Value;
            totalTax = nextTax.Value;
        }

        List<VendorShippingLine> vendorShippings = new(shippingByStore.Count);
        Money totalShipping = Money.Zero(Currency.Egp);

        foreach (KeyValuePair<Guid, Money> pair in shippingByStore)
        {
            vendorShippings.Add(new VendorShippingLine(pair.Key, pair.Value));
            Result<Money> nextShipping = totalShipping.Add(pair.Value);
            if (nextShipping.IsFailure)
            {
                return nextShipping.Error;
            }

            totalShipping = nextShipping.Value;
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
            grandTotalResult.Value));
    }
}
