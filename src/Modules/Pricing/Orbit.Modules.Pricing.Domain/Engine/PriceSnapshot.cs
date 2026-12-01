using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.PriceLists;

namespace Orbit.Modules.Pricing.Domain.Engine;

internal sealed record CartLineInput(SkuId SkuId, int Quantity);

internal sealed record PricingPolicy
{
    private PricingPolicy(decimal defaultTaxRate, decimal defaultCommissionRate)
    {
        DefaultTaxRate = defaultTaxRate;
        DefaultCommissionRate = defaultCommissionRate;
    }

    public decimal DefaultTaxRate { get; }

    public decimal DefaultCommissionRate { get; }

    public static Result<PricingPolicy> Create(decimal defaultTaxRate, decimal defaultCommissionRate)
    {
        if (defaultTaxRate < 0m || defaultTaxRate >= 1m)
        {
            return PriceErrors.InvalidTaxRate;
        }

        if (defaultCommissionRate < 0m || defaultCommissionRate >= 1m)
        {
            return PriceErrors.InvalidCommissionRate;
        }

        return Result.Success(new PricingPolicy(defaultTaxRate, defaultCommissionRate));
    }
}

internal sealed record PriceSnapshotLine(
    SkuId SkuId,
    Guid StoreId,
    string SkuCode,
    Quantity Quantity,
    Money UnitPrice,
    Money GrossAmount,
    Money DiscountAmount,
    Money NetAmount,
    decimal TaxRate,
    Money TaxAmount,
    decimal CommissionRate);

internal sealed record VendorShippingLine(
    Guid StoreId,
    Money ShippingAmount);

internal sealed record PriceSnapshot(
    PriceSnapshotId Id,
    DateTimeOffset PricedAt,
    Currency Currency,
    IReadOnlyList<PriceSnapshotLine> Lines,
    IReadOnlyList<VendorShippingLine> VendorShippings,
    Money TotalGross,
    Money TotalDiscount,
    Money TotalNet,
    Money TotalTax,
    Money TotalShipping,
    Money GrandTotal);
