using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Pricing.Domain.PriceLists.Events;

internal sealed record PriceChangedDomainEvent : DomainEvent
{
    public PriceChangedDomainEvent(
        PriceListId priceListId,
        PriceEntryId priceEntryId,
        Guid storeId,
        SkuId skuId,
        Money? previousUnitPrice,
        Money newUnitPrice,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        PriceListId = priceListId;
        PriceEntryId = priceEntryId;
        StoreId = storeId;
        SkuId = skuId;
        PreviousUnitPrice = previousUnitPrice;
        NewUnitPrice = newUnitPrice;
    }

    public PriceListId PriceListId { get; }

    public PriceEntryId PriceEntryId { get; }

    public Guid StoreId { get; }

    public SkuId SkuId { get; }

    public Money? PreviousUnitPrice { get; }

    public Money NewUnitPrice { get; }
}
