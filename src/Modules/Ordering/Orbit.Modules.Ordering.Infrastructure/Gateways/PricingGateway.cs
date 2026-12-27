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
        ExecuteAsync((api, ct) => api.PriceCartAsync(request, ct), cancellationToken);

    public Task<Result<RedeemCouponResultDto>> RedeemCouponAsync(
        RedeemCouponRequestDto request,
        CancellationToken cancellationToken) =>
        ExecuteAsync((api, ct) => api.RedeemCouponAsync(request, ct), cancellationToken);

    public Task<Result<RevertCouponRedemptionResultDto>> RevertCouponRedemptionAsync(
        RevertCouponRedemptionRequestDto request,
        CancellationToken cancellationToken) =>
        ExecuteAsync((api, ct) => api.RevertCouponRedemptionAsync(request, ct), cancellationToken);

    public Task<Result<ReservePromotionBudgetsResultDto>> ReservePromotionBudgetsAsync(
        ReservePromotionBudgetsRequestDto request,
        CancellationToken cancellationToken) =>
        ExecuteAsync((api, ct) => api.ReservePromotionBudgetsAsync(request, ct), cancellationToken);

    public Task<Result<ReleasePromotionBudgetsResultDto>> ReleasePromotionBudgetsAsync(
        ReleasePromotionBudgetsRequestDto request,
        CancellationToken cancellationToken) =>
        ExecuteAsync((api, ct) => api.ReleasePromotionBudgetsAsync(request, ct), cancellationToken);

    private Task<Result<T>> ExecuteAsync<T>(
        Func<IPricingApi, CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken) =>
        pricingApi is null
            ? Task.FromResult(Result.Failure<T>(CheckoutErrors.GatewayUnavailable(GatewayName)))
            : resiliencePolicy.ExecuteAsync(
                GatewayName,
                ct => operation(pricingApi, ct),
                cancellationToken);
}
