using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Application.Reservations.CommitReservation;
using Orbit.Modules.Inventory.Application.Reservations.ReleaseReservation;
using Orbit.Modules.Inventory.Application.Reservations.ReserveStock;
using Orbit.Modules.Inventory.Contracts;
using Orbit.Modules.Inventory.Contracts.Dtos;

namespace Orbit.Modules.Inventory.Application.PublicApi;

internal sealed class InventoryApi(
    IDispatcher dispatcher,
    IStockItemReadRepository stockItemReadRepository,
    IReservationReadRepository reservationReadRepository) : IInventoryApi
{
    public Task<StockItemDto?> GetStockAsync(Guid skuId, CancellationToken cancellationToken) =>
        stockItemReadRepository.GetBySkuIdAsync(skuId, cancellationToken);

    public Task<IReadOnlyList<StockItemDto>> GetStockBySkuIdsAsync(
        IReadOnlyCollection<Guid> skuIds,
        CancellationToken cancellationToken) =>
        stockItemReadRepository.GetBySkuIdsAsync(skuIds, cancellationToken);

    public async Task<ReserveStockResultDto> ReserveStockAsync(
        ReserveStockRequestDto request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        Result<ReserveStockResultDto> result = await dispatcher
            .SendAsync(
                new ReserveStockCommand(request.OrderGroupId, request.BuyerId, request.Lines),
                cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? result.Value
            : new ReserveStockResultDto(
                Succeeded: false,
                ReservationId: null,
                ExpiresAt: null,
                ErrorCode: result.Error.Code,
                ErrorDescription: result.Error.Description,
                FailedSkuId: null);
    }

    public async Task<ReservationOperationResultDto> CommitReservationAsync(
        Guid reservationId,
        CancellationToken cancellationToken)
    {
        Result result = await dispatcher
            .SendAsync(new CommitReservationCommand(reservationId), cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? new ReservationOperationResultDto(Succeeded: true, ErrorCode: null, ErrorDescription: null)
            : new ReservationOperationResultDto(Succeeded: false, result.Error.Code, result.Error.Description);
    }

    public async Task<ReservationOperationResultDto> ReleaseReservationAsync(
        Guid reservationId,
        string reason,
        CancellationToken cancellationToken)
    {
        Result result = await dispatcher
            .SendAsync(new ReleaseReservationCommand(reservationId, reason), cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? new ReservationOperationResultDto(Succeeded: true, ErrorCode: null, ErrorDescription: null)
            : new ReservationOperationResultDto(Succeeded: false, result.Error.Code, result.Error.Description);
    }

    public Task<ReservationDto?> GetReservationAsync(
        Guid reservationId,
        CancellationToken cancellationToken) =>
        reservationReadRepository.GetByIdAsync(reservationId, cancellationToken);
}
