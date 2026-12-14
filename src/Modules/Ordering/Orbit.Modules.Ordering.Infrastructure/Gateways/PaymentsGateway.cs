using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Application.Checkout;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Contracts.Dtos;

namespace Orbit.Modules.Ordering.Infrastructure.Gateways;

internal sealed class PaymentsGateway(
    GatewayResiliencePolicy resiliencePolicy,
    IPaymentsApi? paymentsApi = null) : IPaymentsCheckoutGateway
{
    private const string GatewayName = "Payments";

    public Task<Result<InitiatePaymentResultDto>> InitiatePaymentAsync(
        InitiatePaymentRequestDto request,
        CancellationToken cancellationToken) =>
        paymentsApi is null
            ? Task.FromResult(Result.Failure<InitiatePaymentResultDto>(CheckoutErrors.GatewayUnavailable(GatewayName)))
            : resiliencePolicy.ExecuteAsync(
                GatewayName,
                ct => paymentsApi.InitiatePaymentAsync(request, ct),
                cancellationToken);

    public Task<Result<PaymentOperationResultDto>> VoidAuthorizationAsync(
        VoidAuthorizationRequestDto request,
        CancellationToken cancellationToken) =>
        paymentsApi is null
            ? Task.FromResult(Result.Failure<PaymentOperationResultDto>(CheckoutErrors.GatewayUnavailable(GatewayName)))
            : resiliencePolicy.ExecuteAsync(
                GatewayName,
                ct => paymentsApi.VoidAuthorizationAsync(request, ct),
                cancellationToken);

    public async Task<Result<IReadOnlyList<ResolvedCommissionRateDto>>?> ResolveCommissionRatesAsync(
        IReadOnlyList<ResolveCommissionRateRequestDto> requests,
        CancellationToken cancellationToken)
    {
        if (paymentsApi is null)
        {
            return Result.Failure<IReadOnlyList<ResolvedCommissionRateDto>>(CheckoutErrors.GatewayUnavailable(GatewayName));
        }

        return await resiliencePolicy
            .ExecuteAsync(
                GatewayName,
                ct => paymentsApi.ResolveCommissionRatesAsync(requests, ct),
                cancellationToken)
            .ConfigureAwait(false);
    }
}
