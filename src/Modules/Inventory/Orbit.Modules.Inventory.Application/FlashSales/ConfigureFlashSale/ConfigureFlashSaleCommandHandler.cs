using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Inventory.Domain.FlashSales;
using Orbit.Modules.Inventory.Domain.StockItems;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Inventory.Application.FlashSales.ConfigureFlashSale;

internal sealed class ConfigureFlashSaleCommandHandler(
    IStockItemRepository stockItemRepository,
    IFlashSaleRuleRepository flashSaleRuleRepository,
    IVendorsApi vendorsApi,
    TimeProvider timeProvider,
    ILogger<ConfigureFlashSaleCommandHandler> logger) : ICommandHandler<ConfigureFlashSaleCommand, FlashSaleRuleDto>
{
    public async Task<Result<FlashSaleRuleDto>> HandleAsync(
        ConfigureFlashSaleCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = InventoryTelemetry.ActivitySource.StartActivity("inventory.configure_flash_sale");
        activity?.SetTag("orbit.inventory.stock_item_id", request.StockItemId);
        activity?.SetTag("orbit.inventory.bucket_count", request.BucketCount);
        activity?.SetTag("orbit.inventory.total_allocated", request.TotalAllocated);

        StockItem? stockItem = await stockItemRepository
            .GetByIdAsync(StockItemId.From(request.StockItemId), cancellationToken)
            .ConfigureAwait(false);

        if (stockItem is null)
        {
            return Result.Failure<FlashSaleRuleDto>(StockErrors.StockItemNotFound);
        }

        if (!stockItem.IsActive)
        {
            return Result.Failure<FlashSaleRuleDto>(StockErrors.StockItemInactive);
        }

        if (!request.IsAdmin)
        {
            bool isMember = await vendorsApi
                .IsStoreMemberAsync(stockItem.StoreId, request.ActorUserId, cancellationToken)
                .ConfigureAwait(false);

            if (!isMember)
            {
                return Result.Failure<FlashSaleRuleDto>(InventoryUseCaseErrors.UnauthorizedStoreAction);
            }
        }

        Result<PurchaseLimit> limitResult = PurchaseLimit.Create(request.MaxPerBuyer);
        if (limitResult.IsFailure)
        {
            return Result.Failure<FlashSaleRuleDto>(limitResult.Error);
        }

        Result<Quantity> allocationResult = Quantity.CreatePositive(request.TotalAllocated);
        if (allocationResult.IsFailure)
        {
            return Result.Failure<FlashSaleRuleDto>(FlashSaleErrors.InvalidAllocation);
        }

        DateTimeOffset utcStartsAt = request.StartsAt.ToUniversalTime();
        DateTimeOffset utcEndsAt = request.EndsAt.ToUniversalTime();

        bool overlaps = await flashSaleRuleRepository
            .HasOverlappingActiveRuleAsync(stockItem.SkuId, utcStartsAt, utcEndsAt, cancellationToken)
            .ConfigureAwait(false);

        if (overlaps)
        {
            return Result.Failure<FlashSaleRuleDto>(FlashSaleErrors.OverlappingActiveFlashSale);
        }

        if (stockItem.Available.Value < request.TotalAllocated)
        {
            return Result.Failure<FlashSaleRuleDto>(FlashSaleErrors.InsufficientStockForAllocation);
        }

        Result<FlashSaleRule> configured = FlashSaleRule.Configure(
            stockItem.StoreId,
            stockItem.Id,
            stockItem.SkuId,
            limitResult.Value,
            allocationResult.Value,
            request.BucketCount,
            utcStartsAt,
            utcEndsAt,
            timeProvider);

        if (configured.IsFailure)
        {
            return Result.Failure<FlashSaleRuleDto>(configured.Error);
        }

        FlashSaleRule rule = configured.Value;

        // Ring-fence flash-sale inventory out of stock_items up front so high-concurrency drops
        // never contend on the single stock_items row.
        Result<StockAdjustment> carveOut = stockItem.Adjust(
            -request.TotalAllocated,
            AdjustmentReason.FlashSaleAllocation,
            reference: rule.Id.Value.ToString("D"),
            request.ActorUserId,
            timeProvider);

        if (carveOut.IsFailure)
        {
            return Result.Failure<FlashSaleRuleDto>(FlashSaleErrors.InsufficientStockForAllocation);
        }

        flashSaleRuleRepository.Add(rule);

        activity?.SetTag("orbit.inventory.flash_sale_rule_id", rule.Id.Value);
        InventoryTelemetry.FlashSalesConfigured.Add(1);
        InventoryTelemetry.FlashSaleConfigured(
            logger,
            rule.Id.Value,
            rule.StoreId,
            rule.SkuId.Value,
            rule.TotalAllocated.Value,
            rule.BucketCount,
            rule.PurchaseLimit.MaxPerBuyer,
            rule.StartsAt,
            rule.EndsAt);

        FlashSaleBucketDto[] buckets =
        [
            .. rule.Buckets
                .OrderBy(static b => b.BucketIndex)
                .Select(static b => new FlashSaleBucketDto(
                    b.Id.Value,
                    b.BucketIndex,
                    b.Allocated.Value,
                    b.Reserved.Value,
                    b.Committed.Value,
                    b.Available.Value)),
        ];

        return Result.Success(new FlashSaleRuleDto(
            rule.Id.Value,
            rule.StoreId,
            rule.StockItemId.Value,
            rule.SkuId.Value,
            rule.PurchaseLimit.MaxPerBuyer,
            rule.TotalAllocated.Value,
            rule.BucketCount,
            rule.StartsAt,
            rule.EndsAt,
            rule.IsActive,
            buckets));
    }
}
