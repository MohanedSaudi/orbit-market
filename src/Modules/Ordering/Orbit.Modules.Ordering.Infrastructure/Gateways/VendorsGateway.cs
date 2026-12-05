using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Application.Orders;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Ordering.Infrastructure.Gateways;

internal sealed class VendorsGateway(
    GatewayResiliencePolicy resiliencePolicy,
    IVendorsApi? vendorsApi = null) : IVendorsStoreGateway
{
    private const string GatewayName = "Vendors";

    public Task<Result<bool>> IsStoreMemberAsync(Guid storeId, Guid userId, CancellationToken cancellationToken) =>
        vendorsApi is null
            ? Task.FromResult(Result.Failure<bool>(OrderUseCaseErrors.VendorsGatewayUnavailable))
            : resiliencePolicy.ExecuteAsync(
                GatewayName,
                ct => vendorsApi.IsStoreMemberAsync(storeId, userId, ct),
                cancellationToken);
}
