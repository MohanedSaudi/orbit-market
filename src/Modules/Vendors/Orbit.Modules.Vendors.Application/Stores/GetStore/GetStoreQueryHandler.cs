using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Application.Abstractions;
using Orbit.Modules.Vendors.Contracts.Dtos;
using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Application.Stores.GetStore;

internal sealed class GetStoreQueryHandler(
    IStoreReadRepository storeReadRepository)
    : IQueryHandler<GetStoreQuery, StoreDto>
{
    public async Task<Result<StoreDto>> HandleAsync(
        GetStoreQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        StoreDto? store = await storeReadRepository
            .GetByIdAsync(request.StoreId, cancellationToken)
            .ConfigureAwait(false);
        if (store is null)
        {
            return StoreUseCaseErrors.StoreNotFound;
        }

        if (!request.IsAdmin)
        {
            bool isMember = await storeReadRepository
                .IsStoreMemberAsync(request.StoreId, request.RequestingUserId, cancellationToken)
                .ConfigureAwait(false);
            if (!isMember)
            {
                return StoreErrors.UnauthorizedStoreAction;
            }
        }

        return Result.Success(store);
    }
}
