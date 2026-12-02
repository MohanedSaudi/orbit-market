using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Contracts;
using Orbit.Modules.Ordering.Application.Checkout;
using Orbit.Modules.Ordering.Domain.Checkout;

namespace Orbit.Modules.Ordering.Infrastructure.Gateways;

internal sealed class IdentityGateway(
    GatewayResiliencePolicy resiliencePolicy,
    IIdentityApi? identityApi = null) : IIdentityCheckoutGateway
{
    private const string GatewayName = "Identity";

    public Task<Result<bool>> IsEmailVerifiedAsync(Guid buyerId, CancellationToken cancellationToken) =>
        identityApi is null
            ? Task.FromResult(Result.Failure<bool>(CheckoutErrors.GatewayUnavailable(GatewayName)))
            : resiliencePolicy.ExecuteAsync(
                GatewayName,
                ct => identityApi.IsEmailVerifiedAsync(buyerId, ct),
                cancellationToken);
}
