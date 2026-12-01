using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.PriceLists.Events;

namespace Orbit.Modules.Pricing.Domain.PriceLists;

internal sealed class PriceList : AggregateRoot<PriceListId>
{
    public const string DefaultListName = "Default EGP";

    private readonly List<PriceEntry> _entries = [];

    private PriceList()
    {
        Name = string.Empty;
        Currency = Currency.Egp;
        FlatShippingFee = Money.Zero(Currency.Egp);
    }

    private PriceList(
        PriceListId id,
        Guid storeId,
        string name,
        Currency currency,
        bool isDefault,
        Money flatShippingFee,
        DateTimeOffset now)
        : base(id)
    {
        StoreId = storeId;
        Name = name;
        Currency = currency;
        IsDefault = isDefault;
        FlatShippingFee = flatShippingFee;
        CreatedAt = now;
        UpdatedAt = now;
    }

    public Guid StoreId { get; private set; }

    public string Name { get; private set; }

    public Currency Currency { get; private set; }

    public bool IsDefault { get; private set; }

    public Money FlatShippingFee { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyCollection<PriceEntry> Entries => _entries.AsReadOnly();

    public static Result<PriceList> CreateDefault(
        Guid storeId,
        Money flatShippingFee,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(flatShippingFee);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (storeId == Guid.Empty)
        {
            return PriceErrors.InvalidStoreId;
        }

        if (flatShippingFee.Currency != Currency.Egp)
        {
            return PriceErrors.UnsupportedCurrency;
        }

        return Result.Success(new PriceList(
            PriceListId.New(timeProvider),
            storeId,
            DefaultListName,
            Currency.Egp,
            isDefault: true,
            flatShippingFee,
            timeProvider.GetUtcNow()));
    }

    public Result<PriceEntry> EnsureDefaultEntry(
        SkuId skuId,
        Guid categoryId,
        string skuCode,
        decimal taxRate,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(skuId);
        ArgumentNullException.ThrowIfNull(timeProvider);

        PriceEntry? existing = _entries.Find(entry => entry.SkuId == skuId);
        if (existing is not null)
        {
            return Result.Success(existing);
        }

        Result<PriceEntry> created = PriceEntry.CreateDefault(
            Id,
            skuId,
            categoryId,
            skuCode,
            taxRate,
            timeProvider);

        if (created.IsFailure)
        {
            return created;
        }

        _entries.Add(created.Value);
        UpdatedAt = timeProvider.GetUtcNow();
        return created;
    }

    public Result<PriceEntry> SetPrice(
        SkuId skuId,
        Money unitPrice,
        DateRange? effectiveWindow,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(skuId);
        ArgumentNullException.ThrowIfNull(unitPrice);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (unitPrice.Currency != Currency)
        {
            return PriceErrors.UnsupportedCurrency;
        }

        if (unitPrice.MinorUnits <= 0)
        {
            return PriceErrors.InvalidUnitPrice;
        }

        PriceEntry? entry = _entries.Find(item => item.SkuId == skuId);
        if (entry is null)
        {
            return PriceErrors.SkuNotFound;
        }

        Money? previousPrice = entry.UpdatePrice(unitPrice, effectiveWindow, timeProvider);
        UpdatedAt = timeProvider.GetUtcNow();

        RaiseDomainEvent(new PriceChangedDomainEvent(
            Id,
            entry.Id,
            StoreId,
            skuId,
            previousPrice,
            unitPrice,
            timeProvider));

        return Result.Success(entry);
    }

    public Result UpdateFlatShippingFee(Money flatShippingFee, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(flatShippingFee);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (flatShippingFee.Currency != Currency)
        {
            return PriceErrors.UnsupportedCurrency;
        }

        FlatShippingFee = flatShippingFee;
        UpdatedAt = timeProvider.GetUtcNow();
        return Result.Success();
    }

    public PriceEntry? GetActiveEntry(SkuId skuId, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(skuId);
        PriceEntry? entry = _entries.Find(item => item.SkuId == skuId);
        return entry is not null && entry.IsEffectiveAt(at) ? entry : null;
    }
}
