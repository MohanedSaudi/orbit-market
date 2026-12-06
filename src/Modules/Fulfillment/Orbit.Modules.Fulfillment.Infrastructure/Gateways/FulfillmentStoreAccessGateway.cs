using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Application.Abstractions;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Fulfillment.Infrastructure.Gateways;

internal sealed class FulfillmentStoreAccessGateway(
    IVendorsApi? vendorsApi = null) : IFulfillmentStoreAccessGateway
{
    private static readonly Error VendorsGatewayUnavailable =
        Error.Failure("Fulfillment.VendorsGatewayUnavailable", "Store membership service is currently unavailable.");

    public async Task<Result<bool>> IsStoreMemberAsync(
        Guid storeId,
        Guid userId,
        CancellationToken cancellationToken)
    {
        if (vendorsApi is null)
        {
            return Result.Failure<bool>(VendorsGatewayUnavailable);
        }

        bool isMember = await vendorsApi
            .IsStoreMemberAsync(storeId, userId, cancellationToken)
            .ConfigureAwait(false);
        return Result.Success(isMember);
    }
}
