using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Fulfillment.Application.Abstractions;

internal interface IFulfillmentStoreAccessGateway
{
    Task<Result<bool>> IsStoreMemberAsync(Guid storeId, Guid userId, CancellationToken cancellationToken);
}
