using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Contracts;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Ordering.Application.Checkout;

namespace Orbit.Modules.Ordering.Infrastructure.Gateways;

internal sealed class InventoryGateway(
    IInventoryApi inventoryApi,
    GatewayResiliencePolicy resiliencePolicy) : IInventoryCheckoutGateway
{
    private const string GatewayName = "Inventory";

    public Task<Result<ReserveStockResultDto>> ReserveStockAsync(
        ReserveStockRequestDto request,
        CancellationToken cancellationToken) =>
        resiliencePolicy.ExecuteAsync(
            GatewayName,
            ct => inventoryApi.ReserveStockAsync(request, ct),
            cancellationToken);

    public Task<Result<ReservationOperationResultDto>> ReleaseReservationAsync(
        Guid reservationId,
        string reason,
        CancellationToken cancellationToken) =>
        resiliencePolicy.ExecuteAsync(
            GatewayName,
            ct => inventoryApi.ReleaseReservationAsync(reservationId, reason, ct),
            cancellationToken);
}
