using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Inventory.Domain.Returns;
using Orbit.Modules.Inventory.Domain.StockItems;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Inventory.Application.Returns.InspectReturnedItem;

internal sealed class InspectReturnedItemCommandHandler(
    IReturnInspectionRepository returnInspectionRepository,
    IStockItemRepository stockItemRepository,
    IVendorsApi vendorsApi,
    TimeProvider timeProvider,
    ILogger<InspectReturnedItemCommandHandler> logger)
    : ICommandHandler<InspectReturnedItemCommand, InspectionResultDto>
{
    public async Task<Result<InspectionResultDto>> HandleAsync(
        InspectReturnedItemCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = InventoryTelemetry.ActivitySource.StartActivity("inventory.inspect_returned_item");
        activity?.SetTag("orbit.inventory.sub_order_id", request.SubOrderId);
        activity?.SetTag("orbit.inventory.stock_item_id", request.StockItemId);
        activity?.SetTag("orbit.inventory.condition", request.Condition);

        if (!Enum.TryParse(request.Condition, ignoreCase: true, out ItemCondition condition)
            || !Enum.IsDefined(condition))
        {
            return Result.Failure<InspectionResultDto>(ReturnErrors.InvalidCondition);
        }

        Result<Quantity> quantityResult = Quantity.Create(request.Quantity);
        if (quantityResult.IsFailure || quantityResult.Value.IsZero)
        {
            return Result.Failure<InspectionResultDto>(ReturnErrors.InvalidQuantity);
        }

        InspectionResult? inspection = await returnInspectionRepository
            .GetBySubOrderIdAsync(request.SubOrderId, cancellationToken)
            .ConfigureAwait(false);
        if (inspection is null)
        {
            return Result.Failure<InspectionResultDto>(ReturnErrors.ReturnNotReceived);
        }

        activity?.SetTag("orbit.inventory.store_id", inspection.StoreId);
        activity?.SetTag("orbit.inventory.inspection_result_id", inspection.Id.Value);

        if (!request.IsAdmin)
        {
            bool isMember = await vendorsApi
                .IsStoreMemberAsync(inspection.StoreId, request.ActorUserId, cancellationToken)
                .ConfigureAwait(false);
            if (!isMember)
            {
                return Result.Failure<InspectionResultDto>(InventoryUseCaseErrors.UnauthorizedStoreAction);
            }
        }

        if (inspection.Status != InspectionStatus.Pending)
        {
            return Result.Failure<InspectionResultDto>(ReturnErrors.AlreadyInspected);
        }

        StockItem? stockItem = await stockItemRepository
            .GetByIdAsync(StockItemId.From(request.StockItemId), cancellationToken)
            .ConfigureAwait(false);
        if (stockItem is null)
        {
            return Result.Failure<InspectionResultDto>(StockErrors.StockItemNotFound);
        }

        if (stockItem.StoreId != inspection.StoreId)
        {
            return Result.Failure<InspectionResultDto>(ReturnErrors.StockItemStoreMismatch);
        }

        if (condition == ItemCondition.Good)
        {
            string reference = $"ReturnInspection:{inspection.SubOrderId:D}";
            Result<StockAdjustment> restockResult = stockItem.Restock(
                quantityResult.Value,
                reference,
                request.ActorUserId,
                timeProvider);
            if (restockResult.IsFailure)
            {
                return Result.Failure<InspectionResultDto>(restockResult.Error);
            }

            Result markResult = inspection.MarkRestocked(
                stockItem.Id,
                stockItem.SkuId,
                quantityResult.Value,
                stockItem.OnHand.Value,
                stockItem.Available.Value,
                request.Notes,
                request.ActorUserId,
                timeProvider);
            if (markResult.IsFailure)
            {
                return Result.Failure<InspectionResultDto>(markResult.Error);
            }

            InventoryTelemetry.ReturnInspections.Add(
                1,
                new KeyValuePair<string, object?>("condition", nameof(ItemCondition.Good)));
            InventoryTelemetry.StockAdjustments.Add(
                1,
                new KeyValuePair<string, object?>("reason", nameof(AdjustmentReason.ReturnedGood)));
            InventoryTelemetry.ReturnedItemRestocked(
                logger,
                inspection.SubOrderId,
                inspection.Id.Value,
                stockItem.Id.Value,
                stockItem.SkuId.Value,
                quantityResult.Value.Value,
                stockItem.OnHand.Value,
                stockItem.Available.Value);
        }
        else
        {
            Result<DamagedStockEntry> damagedResult = inspection.MarkDamaged(
                stockItem.Id,
                stockItem.SkuId,
                stockItem.WarehouseId,
                quantityResult.Value,
                request.Notes,
                request.ActorUserId,
                timeProvider);
            if (damagedResult.IsFailure)
            {
                return Result.Failure<InspectionResultDto>(damagedResult.Error);
            }

            returnInspectionRepository.AddDamagedStock(damagedResult.Value);

            InventoryTelemetry.ReturnInspections.Add(
                1,
                new KeyValuePair<string, object?>("condition", nameof(ItemCondition.Damaged)));
            InventoryTelemetry.DamagedStockUnits.Add(quantityResult.Value.Value);
            InventoryTelemetry.ReturnedItemMarkedDamaged(
                logger,
                inspection.SubOrderId,
                inspection.Id.Value,
                damagedResult.Value.Id.Value,
                stockItem.Id.Value,
                stockItem.SkuId.Value,
                quantityResult.Value.Value);
        }

        return Result.Success(ToDto(inspection));
    }

    private static InspectionResultDto ToDto(InspectionResult inspection) =>
        new(
            inspection.Id.Value,
            inspection.ShipmentId,
            inspection.SubOrderId,
            inspection.StoreId,
            inspection.Status.ToString(),
            inspection.StockItemId?.Value,
            inspection.SkuId?.Value,
            inspection.Quantity?.Value,
            inspection.Condition?.ToString(),
            inspection.Notes,
            inspection.ReceivedAt,
            inspection.InspectedAt);
}
