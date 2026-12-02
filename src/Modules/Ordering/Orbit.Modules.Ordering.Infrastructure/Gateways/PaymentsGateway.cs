using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Application.Checkout;
using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Contracts.Dtos;

namespace Orbit.Modules.Ordering.Infrastructure.Gateways;

internal sealed class PaymentsGateway(
    IPaymentsApi paymentsApi,
    GatewayResiliencePolicy resiliencePolicy) : IPaymentsCheckoutGateway
{
    private const string GatewayName = "Payments";

    public Task<Result<InitiatePaymentResultDto>> InitiatePaymentAsync(
        InitiatePaymentRequestDto request,
        CancellationToken cancellationToken) =>
        resiliencePolicy.ExecuteAsync(
            GatewayName,
            ct => paymentsApi.InitiatePaymentAsync(request, ct),
            cancellationToken);

    public Task<Result<PaymentOperationResultDto>> VoidAuthorizationAsync(
        VoidAuthorizationRequestDto request,
        CancellationToken cancellationToken) =>
        resiliencePolicy.ExecuteAsync(
            GatewayName,
            ct => paymentsApi.VoidAuthorizationAsync(request, ct),
            cancellationToken);
}
