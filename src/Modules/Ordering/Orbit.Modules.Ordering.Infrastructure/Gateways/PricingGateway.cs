using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Application.Checkout;
using Orbit.Modules.Pricing.Contracts;
using Orbit.Modules.Pricing.Contracts.Dtos;

namespace Orbit.Modules.Ordering.Infrastructure.Gateways;

internal sealed class PricingGateway(
    IPricingApi pricingApi,
    GatewayResiliencePolicy resiliencePolicy) : IPricingCheckoutGateway
{
    private const string GatewayName = "Pricing";

    public Task<Result<PriceCartResultDto>> PriceCartAsync(
        PriceCartRequestDto request,
        CancellationToken cancellationToken) =>
        resiliencePolicy.ExecuteAsync(
            GatewayName,
            ct => pricingApi.PriceCartAsync(request, ct),
            cancellationToken);
}
