using Orbit.Modules.Inventory.Contracts.Dtos;

namespace Orbit.Modules.Inventory.Contracts;

public interface IInventoryApi
{
    Task<StockItemDto?> GetStockAsync(Guid skuId, CancellationToken cancellationToken);

    Task<IReadOnlyList<StockItemDto>> GetStockBySkuIdsAsync(
        IReadOnlyCollection<Guid> skuIds,
        CancellationToken cancellationToken);

    Task<ReserveStockResultDto> ReserveStockAsync(
        ReserveStockRequestDto request,
        CancellationToken cancellationToken);

    Task<ReservationOperationResultDto> CommitReservationAsync(
        Guid reservationId,
        CancellationToken cancellationToken);

    Task<ReservationOperationResultDto> ReleaseReservationAsync(
        Guid reservationId,
        string reason,
        CancellationToken cancellationToken);

    Task<ReservationDto?> GetReservationAsync(
        Guid reservationId,
        CancellationToken cancellationToken);
}
