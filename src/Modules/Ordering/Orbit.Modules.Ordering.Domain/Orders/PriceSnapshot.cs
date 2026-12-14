using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ordering.Domain.Orders;

internal sealed record PriceSnapshot
{
    private PriceSnapshot(
        Money unitPrice,
        Money grossAmount,
        Money discountAmount,
        Money netAmount,
        decimal taxRate,
        Money taxAmount,
        decimal commissionRate,
        DateTimeOffset pricedAt,
        long minItemCommissionFeeMinorUnits)
    {
        UnitPrice = unitPrice;
        GrossAmount = grossAmount;
        DiscountAmount = discountAmount;
        NetAmount = netAmount;
        TaxRate = taxRate;
        TaxAmount = taxAmount;
        CommissionRate = commissionRate;
        PricedAt = pricedAt.ToUniversalTime();
        MinItemCommissionFeeMinorUnits = minItemCommissionFeeMinorUnits;
    }

    private PriceSnapshot()
    {
        UnitPrice = Money.Zero(Currency.Egp);
        GrossAmount = Money.Zero(Currency.Egp);
        DiscountAmount = Money.Zero(Currency.Egp);
        NetAmount = Money.Zero(Currency.Egp);
        TaxAmount = Money.Zero(Currency.Egp);
    }

    public Money UnitPrice { get; }

    public Money GrossAmount { get; }

    public Money DiscountAmount { get; }

    public Money NetAmount { get; }

    public decimal TaxRate { get; }

    public Money TaxAmount { get; }

    public decimal CommissionRate { get; }

    public long MinItemCommissionFeeMinorUnits { get; }

    public DateTimeOffset PricedAt { get; }

    public Currency Currency => NetAmount.Currency;

    public static Result<PriceSnapshot> Create(
        Money unitPrice,
        Quantity quantity,
        Money discountAmount,
        decimal taxRate,
        Money taxAmount,
        decimal commissionRate,
        DateTimeOffset pricedAt,
        long minItemCommissionFeeMinorUnits = 0)
    {
        ArgumentNullException.ThrowIfNull(unitPrice);
        ArgumentNullException.ThrowIfNull(quantity);
        ArgumentNullException.ThrowIfNull(discountAmount);
        ArgumentNullException.ThrowIfNull(taxAmount);

        if (quantity.IsZero)
        {
            return SubOrderErrors.InvalidPriceSnapshot("Quantity must be positive to compute a price snapshot.");
        }

        Result<Money> grossResult = unitPrice.Multiply(quantity);
        if (grossResult.IsFailure)
        {
            return SubOrderErrors.InvalidPriceSnapshot(grossResult.Error.Description);
        }

        Result<Money> netResult = grossResult.Value.Subtract(discountAmount);
        if (netResult.IsFailure)
        {
            return SubOrderErrors.InvalidPriceSnapshot(netResult.Error.Description);
        }

        return CreateFromAmounts(
            unitPrice,
            grossResult.Value,
            discountAmount,
            netResult.Value,
            taxRate,
            taxAmount,
            commissionRate,
            pricedAt,
            minItemCommissionFeeMinorUnits);
    }

    public static Result<PriceSnapshot> CreateFromAmounts(
        Money unitPrice,
        Money grossAmount,
        Money discountAmount,
        Money netAmount,
        decimal taxRate,
        Money taxAmount,
        decimal commissionRate,
        DateTimeOffset pricedAt,
        long minItemCommissionFeeMinorUnits = 0)
    {
        ArgumentNullException.ThrowIfNull(unitPrice);
        ArgumentNullException.ThrowIfNull(grossAmount);
        ArgumentNullException.ThrowIfNull(discountAmount);
        ArgumentNullException.ThrowIfNull(netAmount);
        ArgumentNullException.ThrowIfNull(taxAmount);

        Currency currency = unitPrice.Currency;
        if (grossAmount.Currency != currency ||
            discountAmount.Currency != currency ||
            netAmount.Currency != currency ||
            taxAmount.Currency != currency)
        {
            return SubOrderErrors.CurrencyMismatch;
        }

        if (discountAmount.MinorUnits > grossAmount.MinorUnits)
        {
            return SubOrderErrors.InvalidPriceSnapshot("Discount amount cannot exceed gross amount.");
        }

        if (grossAmount.MinorUnits - discountAmount.MinorUnits != netAmount.MinorUnits)
        {
            return SubOrderErrors.InvalidPriceSnapshot("Net amount must equal gross amount minus discount amount.");
        }

        if (taxRate < 0m || taxRate >= 1m)
        {
            return SubOrderErrors.InvalidPriceSnapshot("Tax rate must be at least 0 and less than 1.");
        }

        if (taxRate == 0m && !taxAmount.IsZero)
        {
            return SubOrderErrors.InvalidPriceSnapshot("Tax amount must be zero when tax rate is 0%.");
        }

        if (taxAmount.MinorUnits > netAmount.MinorUnits)
        {
            return SubOrderErrors.InvalidPriceSnapshot("VAT-inclusive tax amount cannot exceed net amount.");
        }

        if (commissionRate < 0m || commissionRate > 1m)
        {
            return SubOrderErrors.InvalidPriceSnapshot("Commission rate must be between 0 and 1.");
        }

        if (minItemCommissionFeeMinorUnits < 0)
        {
            return SubOrderErrors.InvalidPriceSnapshot("Minimum item commission fee cannot be negative.");
        }

        return Result.Success(new PriceSnapshot(
            unitPrice,
            grossAmount,
            discountAmount,
            netAmount,
            taxRate,
            taxAmount,
            commissionRate,
            pricedAt,
            minItemCommissionFeeMinorUnits));
    }
}
