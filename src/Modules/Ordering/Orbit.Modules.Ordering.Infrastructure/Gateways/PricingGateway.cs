using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Application.Checkout;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Pricing.Contracts;
using Orbit.Modules.Pricing.Contracts.Dtos;

namespace Orbit.Modules.Ordering.Infrastructure.Gateways;

internal sealed class PricingGateway(
    GatewayResiliencePolicy resiliencePolicy,
    IPricingApi? pricingApi = null) : IPricingCheckoutGateway
{
    private const string GatewayName = "Pricing";

    public Task<Result<PriceCartResultDto>> PriceCartAsync(
        PriceCartRequestDto request,
        CancellationToken cancellationToken) =>
        pricingApi is null
            ? Task.FromResult(Result.Failure<PriceCartResultDto>(CheckoutErrors.GatewayUnavailable(GatewayName)))
            : resiliencePolicy.ExecuteAsync(
                GatewayName,
                ct => pricingApi.PriceCartAsync(request, ct),
                cancellationToken);
}
