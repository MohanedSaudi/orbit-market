namespace Orbit.Modules.Pricing.Domain.PriceLists;

internal interface IPriceListRepository
{
    Task<PriceList?> GetDefaultByStoreIdAsync(Guid storeId, CancellationToken cancellationToken);

    Task<PriceList?> GetBySkuIdAsync(SkuId skuId, CancellationToken cancellationToken);

    Task<IReadOnlyList<PriceList>> GetBySkuIdsAsync(
        IReadOnlyCollection<SkuId> skuIds,
        CancellationToken cancellationToken);

    void Add(PriceList priceList);
}
