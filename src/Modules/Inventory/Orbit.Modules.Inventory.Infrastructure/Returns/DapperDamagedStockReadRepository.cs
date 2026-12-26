using System.Data.Common;

using Dapper;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Contracts.Dtos;

namespace Orbit.Modules.Inventory.Infrastructure.Returns;

internal sealed class DapperDamagedStockReadRepository(
    IDbConnectionFactory connectionFactory) : IDamagedStockReadRepository
{
    private const string ListByStoreSql = """
        SELECT id AS DamagedStockEntryId,
               inspection_result_id AS InspectionResultId,
               stock_item_id AS StockItemId,
               store_id AS StoreId,
               sku_id AS SkuId,
               warehouse_id AS WarehouseId,
               sub_order_id AS SubOrderId,
               shipment_id AS ShipmentId,
               quantity AS Quantity,
               notes AS Notes,
               recorded_by_user_id AS RecordedByUserId,
               recorded_at AS RecordedAt
        FROM inventory.damaged_stock
        WHERE store_id = @StoreId
        ORDER BY recorded_at DESC, id DESC
        LIMIT @Limit;
        """;

    public async Task<IReadOnlyList<DamagedStockItemDto>> ListByStoreAsync(
        Guid storeId,
        int limit,
        CancellationToken cancellationToken)
    {
        if (storeId == Guid.Empty)
        {
            return [];
        }

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        IEnumerable<DamagedStockRow> rows = await connection
            .QueryAsync<DamagedStockRow>(new CommandDefinition(
                ListByStoreSql,
                new { StoreId = storeId, Limit = limit },
                cancellationToken: cancellationToken))
            .ConfigureAwait(false);

        return [.. rows.Select(static r => r.ToDto())];
    }

    private sealed class DamagedStockRow
    {
        public Guid DamagedStockEntryId { get; init; }
        public Guid InspectionResultId { get; init; }
        public Guid StockItemId { get; init; }
        public Guid StoreId { get; init; }
        public Guid SkuId { get; init; }
        public Guid WarehouseId { get; init; }
        public Guid SubOrderId { get; init; }
        public Guid ShipmentId { get; init; }
        public int Quantity { get; init; }
        public string? Notes { get; init; }
        public Guid RecordedByUserId { get; init; }
        public DateTimeOffset RecordedAt { get; init; }

        public DamagedStockItemDto ToDto() => new(
            DamagedStockEntryId,
            InspectionResultId,
            StockItemId,
            StoreId,
            SkuId,
            WarehouseId,
            SubOrderId,
            ShipmentId,
            Quantity,
            Notes,
            RecordedByUserId,
            RecordedAt);
    }
}
