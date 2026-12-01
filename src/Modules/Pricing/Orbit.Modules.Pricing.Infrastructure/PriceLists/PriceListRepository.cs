using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Pricing.Infrastructure.Persistence;

namespace Orbit.Modules.Pricing.Infrastructure.PriceLists;

internal sealed class PriceListRepository(PricingDbContext dbContext) : IPriceListRepository
{
    public Task<PriceList?> GetDefaultByStoreIdAsync(Guid storeId, CancellationToken cancellationToken) =>
        dbContext.PriceLists
            .Include("_entries")
            .FirstOrDefaultAsync(list => list.StoreId == storeId && list.IsDefault, cancellationToken);

    public Task<PriceList?> GetBySkuIdAsync(SkuId skuId, CancellationToken cancellationToken) =>
        dbContext.PriceLists
            .Include("_entries")
            .FirstOrDefaultAsync(
                list => EF.Property<List<PriceEntry>>(list, "_entries").Any(entry => entry.SkuId == skuId),
                cancellationToken);

    public async Task<IReadOnlyList<PriceList>> GetBySkuIdsAsync(
        IReadOnlyCollection<SkuId> skuIds,
        CancellationToken cancellationToken)
    {
        if (skuIds.Count == 0)
        {
            return [];
        }

        List<PriceList> lists = await dbContext.PriceLists
            .Include("_entries")
            .Where(list => EF.Property<List<PriceEntry>>(list, "_entries").Any(entry => skuIds.Contains(entry.SkuId)))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return lists;
    }

    public void Add(PriceList priceList)
    {
        ArgumentNullException.ThrowIfNull(priceList);
        dbContext.PriceLists.Add(priceList);
    }
}
