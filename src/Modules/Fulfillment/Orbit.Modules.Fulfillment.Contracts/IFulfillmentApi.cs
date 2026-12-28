using Orbit.Modules.Fulfillment.Contracts.Dtos;

namespace Orbit.Modules.Fulfillment.Contracts;

public interface IFulfillmentApi
{
    Task<ShipmentDto?> GetShipmentBySubOrderIdAsync(
        Guid subOrderId,
        CancellationToken cancellationToken);

    Task<ShipmentDto?> GetReturnShipmentBySubOrderIdAsync(
        Guid subOrderId,
        CancellationToken cancellationToken);

    Task<PendingShipmentDto?> GetPendingShipmentBySubOrderIdAsync(
        Guid subOrderId,
        CancellationToken cancellationToken);
}
