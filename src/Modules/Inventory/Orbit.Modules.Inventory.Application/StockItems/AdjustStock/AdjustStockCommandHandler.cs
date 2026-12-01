using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Inventory.Domain.StockItems;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Inventory.Application.StockItems.AdjustStock;

internal sealed class AdjustStockCommandHandler(
    IStockItemRepository stockItemRepository,
    IVendorsApi vendorsApi,
    TimeProvider timeProvider,
    ILogger<AdjustStockCommandHandler> logger) : ICommandHandler<AdjustStockCommand, StockItemDto>
{
    public async Task<Result<StockItemDto>> HandleAsync(
        AdjustStockCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = InventoryTelemetry.ActivitySource.StartActivity("inventory.adjust_stock");
        activity?.SetTag("orbit.inventory.stock_item_id", request.StockItemId);
        activity?.SetTag("orbit.inventory.delta", request.Delta);

        if (!Enum.TryParse(request.Reason, ignoreCase: true, out AdjustmentReason parsedReason))
        {
            return Result.Failure<StockItemDto>(InventoryUseCaseErrors.InvalidAdjustmentReason);
        }

        StockItem? stockItem = await stockItemRepository
            .GetByIdAsync(StockItemId.From(request.StockItemId), cancellationToken)
            .ConfigureAwait(false);

        if (stockItem is null)
        {
            return Result.Failure<StockItemDto>(StockErrors.StockItemNotFound);
        }

        if (!request.IsAdmin)
        {
            bool isMember = await vendorsApi
                .IsStoreMemberAsync(stockItem.StoreId, request.ActorUserId, cancellationToken)
                .ConfigureAwait(false);

            if (!isMember)
            {
                return Result.Failure<StockItemDto>(InventoryUseCaseErrors.UnauthorizedStoreAction);
            }
        }

        Result<StockAdjustment> adjustResult = stockItem.Adjust(
            request.Delta,
            parsedReason,
            request.Reference,
            request.ActorUserId,
            timeProvider);

        if (adjustResult.IsFailure)
        {
            return Result.Failure<StockItemDto>(adjustResult.Error);
        }

        string reasonName = parsedReason.ToString();
        int availableValue = stockItem.Available.Value;
        InventoryTelemetry.StockAdjustments.Add(
            1,
            new KeyValuePair<string, object?>("reason", reasonName));
        InventoryTelemetry.StockAdjusted(
            logger,
            stockItem.Id.Value,
            stockItem.SkuId.Value,
            request.Delta,
            reasonName,
            stockItem.OnHand.Value,
            availableValue);

        return Result.Success(new StockItemDto(
            stockItem.Id.Value,
            stockItem.StoreId,
            stockItem.SkuId.Value,
            stockItem.WarehouseId.Value,
            stockItem.SkuCode,
            stockItem.OnHand.Value,
            stockItem.Reserved.Value,
            availableValue,
            stockItem.LowStockThreshold,
            stockItem.IsActive,
            stockItem.UpdatedAt));
    }
}
