using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.PriceLists.SetPrice;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Domain.PriceLists;

namespace Orbit.Modules.Pricing.Application.PriceLists.GetSkuPrice;

internal sealed class GetSkuPriceQueryHandler(
    IPriceListRepository priceListRepository,
    TimeProvider timeProvider) : IQueryHandler<GetSkuPriceQuery, SkuPriceDto?>
{
    public async Task<Result<SkuPriceDto?>> HandleAsync(
        GetSkuPriceQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        SkuId skuId = SkuId.From(request.SkuId);
        PriceList? priceList = await priceListRepository
            .GetBySkuIdAsync(skuId, cancellationToken)
            .ConfigureAwait(false);

        if (priceList is null)
        {
            return Result.Success<SkuPriceDto?>(null);
        }

        PriceEntry? entry = priceList.GetActiveEntry(skuId, timeProvider.GetUtcNow());
        return Result.Success(entry is null ? null : SetPriceCommandHandler.ToDto(priceList, entry));
    }
}
