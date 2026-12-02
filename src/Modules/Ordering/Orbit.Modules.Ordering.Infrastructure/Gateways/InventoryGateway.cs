using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Contracts;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Ordering.Application.Checkout;
using Orbit.Modules.Ordering.Domain.Checkout;

namespace Orbit.Modules.Ordering.Infrastructure.Gateways;

internal sealed class InventoryGateway(
    GatewayResiliencePolicy resiliencePolicy,
    IInventoryApi? inventoryApi = null) : IInventoryCheckoutGateway
{
    private const string GatewayName = "Inventory";

    public Task<Result<ReserveStockResultDto>> ReserveStockAsync(
        ReserveStockRequestDto request,
        CancellationToken cancellationToken) =>
        inventoryApi is null
            ? Task.FromResult(Result.Failure<ReserveStockResultDto>(CheckoutErrors.GatewayUnavailable(GatewayName)))
            : resiliencePolicy.ExecuteAsync(
                GatewayName,
                ct => inventoryApi.ReserveStockAsync(request, ct),
                cancellationToken);

    public Task<Result<ReservationOperationResultDto>> ReleaseReservationAsync(
        Guid reservationId,
        string reason,
        CancellationToken cancellationToken) =>
        inventoryApi is null
            ? Task.FromResult(Result.Failure<ReservationOperationResultDto>(CheckoutErrors.GatewayUnavailable(GatewayName)))
            : resiliencePolicy.ExecuteAsync(
                GatewayName,
                ct => inventoryApi.ReleaseReservationAsync(reservationId, reason, ct),
                cancellationToken);
}
