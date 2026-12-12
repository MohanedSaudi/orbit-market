using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Inventory.Domain.FlashSales;

namespace Orbit.Modules.Inventory.Application.FlashSales.GetFlashSale;

internal sealed class GetFlashSaleQueryHandler(
    IFlashSaleReadRepository readRepository,
    TimeProvider timeProvider) : IQueryHandler<GetFlashSaleQuery, FlashSaleRuleDto>
{
    public async Task<Result<FlashSaleRuleDto>> HandleAsync(
        GetFlashSaleQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        FlashSaleRuleDto? active = await readRepository
            .GetActiveBySkuIdAsync(request.SkuId, timeProvider.GetUtcNow(), cancellationToken)
            .ConfigureAwait(false);

        return active is null
            ? Result.Failure<FlashSaleRuleDto>(FlashSaleErrors.FlashSaleNotFound)
            : Result.Success(active);
    }
}
