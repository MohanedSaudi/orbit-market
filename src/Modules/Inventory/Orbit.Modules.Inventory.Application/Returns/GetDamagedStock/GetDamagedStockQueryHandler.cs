using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Inventory.Application.Returns.GetDamagedStock;

internal sealed class GetDamagedStockQueryHandler(
    IDamagedStockReadRepository readRepository,
    IVendorsApi vendorsApi) : IQueryHandler<GetDamagedStockQuery, GetDamagedStockResponse>
{
    public async Task<Result<GetDamagedStockResponse>> HandleAsync(
        GetDamagedStockQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!request.IsAdmin)
        {
            bool isMember = await vendorsApi
                .IsStoreMemberAsync(request.StoreId, request.ActorUserId, cancellationToken)
                .ConfigureAwait(false);
            if (!isMember)
            {
                return Result.Failure<GetDamagedStockResponse>(InventoryUseCaseErrors.UnauthorizedStoreAction);
            }
        }

        IReadOnlyList<DamagedStockItemDto> items = await readRepository
            .ListByStoreAsync(request.StoreId, request.Limit, cancellationToken)
            .ConfigureAwait(false);

        return Result.Success(new GetDamagedStockResponse(request.StoreId, items));
    }
}
