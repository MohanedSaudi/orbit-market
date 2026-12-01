using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Pricing.Domain.PriceLists.Events;

namespace Orbit.Modules.Pricing.Domain.Tests.PriceLists;

public sealed class PriceListTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CreateDefault_WithValidStoreAndEgpShipping_CreatesActiveDefaultList()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Money shipping = Money.FromMinorUnits(5000, Currency.Egp).Value;

        Result<PriceList> result = PriceList.CreateDefault(storeId, shipping, clock);

        Assert.True(result.IsSuccess);
        PriceList list = result.Value;
        Assert.Equal(storeId, list.StoreId);
        Assert.Equal(Currency.Egp, list.Currency);
        Assert.True(list.IsDefault);
        Assert.Equal(shipping, list.FlatShippingFee);
        Assert.Equal(BaseTime, list.CreatedAt);
        Assert.Empty(list.Entries);
    }

    [Fact]
    public void CreateDefault_WithEmptyStoreOrNonEgpShipping_ReturnsValidationFailure()
    {
        FakeTimeProvider clock = new(BaseTime);
        Money egp = Money.FromMinorUnits(5000, Currency.Egp).Value;
        Money usd = Money.FromMinorUnits(500, Currency.Usd).Value;

        Result<PriceList> emptyStore = PriceList.CreateDefault(Guid.Empty, egp, clock);
        Result<PriceList> wrongCurrency = PriceList.CreateDefault(Guid.CreateVersion7(BaseTime), usd, clock);

        Assert.True(emptyStore.IsFailure);
        Assert.Equal(PriceErrors.InvalidStoreId.Code, emptyStore.Error.Code);
        Assert.True(wrongCurrency.IsFailure);
        Assert.Equal(PriceErrors.UnsupportedCurrency.Code, wrongCurrency.Error.Code);
    }

    [Fact]
    public void EnsureDefaultEntry_SeedsUnpricedEntryAndIsIdempotentAfterPriceSet()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid categoryId = Guid.CreateVersion7(BaseTime);
        SkuId skuId = SkuId.From(Guid.CreateVersion7(BaseTime));
        PriceList list = PriceList.CreateDefault(storeId, Money.FromMinorUnits(5000, Currency.Egp).Value, clock).Value;

        Result<PriceEntry> seeded = list.EnsureDefaultEntry(skuId, categoryId, "SKU-001", 0.14m, clock);

        Assert.True(seeded.IsSuccess);
        Assert.False(seeded.Value.IsPriced);
        Assert.Equal(Money.Zero(Currency.Egp), seeded.Value.UnitPrice);
        Assert.Equal(0.14m, seeded.Value.TaxRate);

        clock.Advance(TimeSpan.FromMinutes(5));
        Money price = Money.FromMinorUnits(11400, Currency.Egp).Value;
        Result<PriceEntry> setResult = list.SetPrice(skuId, price, effectiveWindow: null, clock);
        Assert.True(setResult.IsSuccess);
        Assert.True(setResult.Value.IsPriced);

        clock.Advance(TimeSpan.FromMinutes(5));
        Result<PriceEntry> replayed = list.EnsureDefaultEntry(skuId, categoryId, "SKU-001", 0.14m, clock);

        Assert.True(replayed.IsSuccess);
        Assert.Single(list.Entries);
        Assert.True(replayed.Value.IsPriced);
        Assert.Equal(price, replayed.Value.UnitPrice);
    }

    [Fact]
    public void SetPrice_ValidatesPositiveEgpAndRaisesPriceChangedDomainEvent()
    {
        FakeTimeProvider clock = new(BaseTime);
        PriceList list = PriceList.CreateDefault(
            Guid.CreateVersion7(BaseTime),
            Money.FromMinorUnits(5000, Currency.Egp).Value,
            clock).Value;
        SkuId skuId = SkuId.From(Guid.CreateVersion7(BaseTime));
        list.EnsureDefaultEntry(skuId, Guid.CreateVersion7(BaseTime), "SKU-002", 0.14m, clock);

        Result<PriceEntry> zeroResult = list.SetPrice(skuId, Money.Zero(Currency.Egp), null, clock);
        Assert.True(zeroResult.IsFailure);
        Assert.Equal(PriceErrors.InvalidUnitPrice.Code, zeroResult.Error.Code);

        Result<PriceEntry> usdResult = list.SetPrice(skuId, Money.FromMinorUnits(1000, Currency.Usd).Value, null, clock);
        Assert.True(usdResult.IsFailure);
        Assert.Equal(PriceErrors.UnsupportedCurrency.Code, usdResult.Error.Code);

        Money firstPrice = Money.FromMinorUnits(11400, Currency.Egp).Value;
        Result<PriceEntry> first = list.SetPrice(skuId, firstPrice, null, clock);
        Assert.True(first.IsSuccess);

        PriceChangedDomainEvent firstEvent = Assert.Single(list.DomainEvents.OfType<PriceChangedDomainEvent>());
        Assert.Null(firstEvent.PreviousUnitPrice);
        Assert.Equal(firstPrice, firstEvent.NewUnitPrice);

        list.ClearDomainEvents();
        clock.Advance(TimeSpan.FromHours(1));

        Money secondPrice = Money.FromMinorUnits(15000, Currency.Egp).Value;
        Result<PriceEntry> second = list.SetPrice(skuId, secondPrice, null, clock);
        Assert.True(second.IsSuccess);

        PriceChangedDomainEvent secondEvent = Assert.Single(list.DomainEvents.OfType<PriceChangedDomainEvent>());
        Assert.Equal(firstPrice, secondEvent.PreviousUnitPrice);
        Assert.Equal(secondPrice, secondEvent.NewUnitPrice);
    }

    [Fact]
    public void GetActiveEntry_RespectsEffectiveWindow()
    {
        FakeTimeProvider clock = new(BaseTime);
        PriceList list = PriceList.CreateDefault(
            Guid.CreateVersion7(BaseTime),
            Money.FromMinorUnits(5000, Currency.Egp).Value,
            clock).Value;
        SkuId skuId = SkuId.From(Guid.CreateVersion7(BaseTime));
        list.EnsureDefaultEntry(skuId, Guid.CreateVersion7(BaseTime), "SKU-WIN", 0.14m, clock);
        DateRange window = DateRange.Create(BaseTime.AddHours(1), BaseTime.AddHours(2)).Value;

        Result<PriceEntry> result = list.SetPrice(skuId, Money.FromMinorUnits(20000, Currency.Egp).Value, window, clock);

        Assert.True(result.IsSuccess);
        Assert.Null(list.GetActiveEntry(skuId, BaseTime));
        Assert.NotNull(list.GetActiveEntry(skuId, BaseTime.AddHours(1).AddMinutes(30)));
        Assert.Null(list.GetActiveEntry(skuId, BaseTime.AddHours(2)));
    }
}
