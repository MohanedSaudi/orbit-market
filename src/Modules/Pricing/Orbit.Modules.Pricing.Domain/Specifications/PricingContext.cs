using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.PriceLists;

namespace Orbit.Modules.Pricing.Domain.Specifications;

internal sealed record PricingLine(
    SkuId SkuId,
    Guid StoreId,
    Guid CategoryId,
    Quantity Quantity,
    Money UnitPrice,
    bool IsFlashSale = false,
    Money? ExactLineAmount = null)
{
    public Result<Money> GrossAmount =>
        ExactLineAmount is not null ? Result.Success(ExactLineAmount) : UnitPrice.Multiply(Quantity);
}

internal sealed record PricingContext(
    DateTimeOffset EvaluatedAt,
    Currency Currency,
    IReadOnlyList<PricingLine> Lines,
    bool IsFirstOrder = false,
    IReadOnlySet<string>? BuyerSegments = null,
    IReadOnlyDictionary<Guid, Money>? VendorShippingFees = null)
{
    public Result<Money> VendorSubtotal(Guid storeId)
    {
        Money total = Money.Zero(Currency);
        foreach (PricingLine line in Lines)
        {
            if (line.StoreId != storeId)
            {
                continue;
            }

            if (line.UnitPrice.Currency != Currency)
            {
                return SpecificationErrors.CurrencyMismatch;
            }

            Result<Money> gross = line.GrossAmount;
            if (gross.IsFailure)
            {
                return gross.Error;
            }

            Result<Money> next = total.Add(gross.Value);
            if (next.IsFailure)
            {
                return next.Error;
            }

            total = next.Value;
        }

        return Result.Success(total);
    }

    public Result<Money> VendorShippingFee(Guid storeId)
    {
        if (VendorShippingFees is null || !VendorShippingFees.TryGetValue(storeId, out Money? fee))
        {
            return Result.Success(Money.Zero(Currency));
        }

        return fee.Currency == Currency
            ? Result.Success(fee)
            : SpecificationErrors.CurrencyMismatch;
    }
}
