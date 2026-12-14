using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Pricing.Contracts.Dtos;

namespace Orbit.Modules.Ordering.Application.Checkout;

internal interface IIdentityCheckoutGateway
{
    Task<Result<bool>> IsEmailVerifiedAsync(Guid buyerId, CancellationToken cancellationToken);
}

internal interface IPricingCheckoutGateway
{
    Task<Result<PriceCartResultDto>> PriceCartAsync(
        PriceCartRequestDto request,
        CancellationToken cancellationToken);
}

internal interface IInventoryCheckoutGateway
{
    Task<Result<ReserveStockResultDto>> ReserveStockAsync(
        ReserveStockRequestDto request,
        CancellationToken cancellationToken);

    Task<Result<ReservationOperationResultDto>> ReleaseReservationAsync(
        Guid reservationId,
        string reason,
        CancellationToken cancellationToken);
}

internal interface IPaymentsCheckoutGateway
{
    Task<Result<InitiatePaymentResultDto>> InitiatePaymentAsync(
        InitiatePaymentRequestDto request,
        CancellationToken cancellationToken);

    Task<Result<PaymentOperationResultDto>> VoidAuthorizationAsync(
        VoidAuthorizationRequestDto request,
        CancellationToken cancellationToken);

    Task<Result<IReadOnlyList<ResolvedCommissionRateDto>>?> ResolveCommissionRatesAsync(
        IReadOnlyList<ResolveCommissionRateRequestDto> requests,
        CancellationToken cancellationToken) =>
        Task.FromResult<Result<IReadOnlyList<ResolvedCommissionRateDto>>?>(null);
}
