using System.Data.Common;

using Dapper;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Contracts.Dtos;

namespace Orbit.Modules.Inventory.Infrastructure.StockItems;

internal sealed class DapperStockItemReadRepository(
    IDbConnectionFactory connectionFactory) : IStockItemReadRepository
{
    private const string GetBySkuIdSql = """
        SELECT si.id AS StockItemId,
               si.store_id AS StoreId,
               si.sku_id AS SkuId,
               si.warehouse_id AS WarehouseId,
               si.sku_code AS SkuCode,
               si.on_hand AS OnHand,
               si.reserved AS Reserved,
               (si.on_hand - si.reserved) AS Available,
               si.low_stock_threshold AS LowStockThreshold,
               si.is_active AS IsActive,
               si.updated_at AS UpdatedAt
        FROM inventory.stock_items si
        INNER JOIN inventory.warehouses w ON w.id = si.warehouse_id
        WHERE si.sku_id = @SkuId
        ORDER BY w.is_default DESC, si.is_active DESC, si.id ASC
        LIMIT 1;
        """;

    private const string GetBySkuIdsSql = """
        SELECT DISTINCT ON (si.sku_id)
               si.id AS StockItemId,
               si.store_id AS StoreId,
               si.sku_id AS SkuId,
               si.warehouse_id AS WarehouseId,
               si.sku_code AS SkuCode,
               si.on_hand AS OnHand,
               si.reserved AS Reserved,
               (si.on_hand - si.reserved) AS Available,
               si.low_stock_threshold AS LowStockThreshold,
               si.is_active AS IsActive,
               si.updated_at AS UpdatedAt
        FROM inventory.stock_items si
        INNER JOIN inventory.warehouses w ON w.id = si.warehouse_id
        WHERE si.sku_id = ANY(@SkuIds)
        ORDER BY si.sku_id ASC, w.is_default DESC, si.is_active DESC, si.id ASC;
        """;

    public async Task<StockItemDto?> GetBySkuIdAsync(Guid skuId, CancellationToken cancellationToken)
    {
        if (skuId == Guid.Empty)
        {
            return null;
        }

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        StockItemRow? row = await connection.QuerySingleOrDefaultAsync<StockItemRow>(
            new CommandDefinition(
                commandText: GetBySkuIdSql,
                parameters: new { SkuId = skuId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return row?.ToDto();
    }

    public async Task<IReadOnlyList<StockItemDto>> GetBySkuIdsAsync(
        IReadOnlyCollection<Guid> skuIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(skuIds);

        Guid[] filtered = [.. skuIds.Where(static id => id != Guid.Empty).Distinct()];
        if (filtered.Length == 0)
        {
            return [];
        }

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        IEnumerable<StockItemRow> rows = await connection.QueryAsync<StockItemRow>(
            new CommandDefinition(
                commandText: GetBySkuIdsSql,
                parameters: new { SkuIds = filtered },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return [.. rows.Select(static r => r.ToDto())];
    }

    private sealed class StockItemRow
    {
        public Guid StockItemId { get; init; }
        public Guid StoreId { get; init; }
        public Guid SkuId { get; init; }
        public Guid WarehouseId { get; init; }
        public string SkuCode { get; init; } = string.Empty;
        public int OnHand { get; init; }
        public int Reserved { get; init; }
        public int Available { get; init; }
        public int LowStockThreshold { get; init; }
        public bool IsActive { get; init; }
        public DateTimeOffset UpdatedAt { get; init; }

        public StockItemDto ToDto() => new(
            StockItemId,
            StoreId,
            SkuId,
            WarehouseId,
            SkuCode,
            OnHand,
            Reserved,
            Available,
            LowStockThreshold,
            IsActive,
            UpdatedAt);
    }
}
