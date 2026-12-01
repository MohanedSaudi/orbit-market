using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Pricing.Domain.PriceLists;

internal sealed class PriceEntry : Entity<PriceEntryId>
{
    private PriceEntry()
    {
        PriceListId = default!;
        SkuId = default!;
        SkuCode = string.Empty;
        UnitPrice = Money.Zero(Currency.Egp);
    }

    private PriceEntry(
        PriceEntryId id,
        PriceListId priceListId,
        SkuId skuId,
        Guid categoryId,
        string skuCode,
        Money unitPrice,
        decimal taxRate,
        bool isPriced,
        DateRange? effectiveWindow,
        DateTimeOffset now)
        : base(id)
    {
        PriceListId = priceListId;
        SkuId = skuId;
        CategoryId = categoryId;
        SkuCode = skuCode;
        UnitPrice = unitPrice;
        TaxRate = taxRate;
        IsPriced = isPriced;
        EffectiveWindow = effectiveWindow;
        CreatedAt = now;
        UpdatedAt = now;
    }

    public PriceListId PriceListId { get; private set; }

    public SkuId SkuId { get; private set; }

    public Guid CategoryId { get; private set; }

    public string SkuCode { get; private set; }

    public Money UnitPrice { get; private set; }

    public decimal TaxRate { get; private set; }

    public bool IsPriced { get; private set; }

    public DateRange? EffectiveWindow { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Result<PriceEntry> CreateDefault(
        PriceListId priceListId,
        SkuId skuId,
        Guid categoryId,
        string skuCode,
        decimal taxRate,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(priceListId);
        ArgumentNullException.ThrowIfNull(skuId);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (string.IsNullOrWhiteSpace(skuCode))
        {
            return PriceErrors.InvalidSkuCode;
        }

        if (taxRate < 0m || taxRate >= 1m)
        {
            return PriceErrors.InvalidTaxRate;
        }

        return Result.Success(new PriceEntry(
            PriceEntryId.New(timeProvider),
            priceListId,
            skuId,
            categoryId,
            skuCode.Trim(),
            Money.Zero(Currency.Egp),
            taxRate,
            isPriced: false,
            effectiveWindow: null,
            timeProvider.GetUtcNow()));
    }

    public Money? UpdatePrice(Money unitPrice, DateRange? effectiveWindow, TimeProvider timeProvider)
    {
        Money? previous = IsPriced ? UnitPrice : null;
        UnitPrice = unitPrice;
        EffectiveWindow = effectiveWindow;
        IsPriced = true;
        UpdatedAt = timeProvider.GetUtcNow();
        return previous;
    }

    public bool IsEffectiveAt(DateTimeOffset instant) =>
        EffectiveWindow is null || EffectiveWindow.Contains(instant);
}
