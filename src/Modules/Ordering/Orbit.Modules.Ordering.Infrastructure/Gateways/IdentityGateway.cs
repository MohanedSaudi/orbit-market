using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Contracts;
using Orbit.Modules.Ordering.Application.Checkout;

namespace Orbit.Modules.Ordering.Infrastructure.Gateways;

internal sealed class IdentityGateway(
    IIdentityApi identityApi,
    GatewayResiliencePolicy resiliencePolicy) : IIdentityCheckoutGateway
{
    private const string GatewayName = "Identity";

    public Task<Result<bool>> IsEmailVerifiedAsync(Guid buyerId, CancellationToken cancellationToken) =>
        resiliencePolicy.ExecuteAsync(
            GatewayName,
            ct => identityApi.IsEmailVerifiedAsync(buyerId, ct),
            cancellationToken);
}
