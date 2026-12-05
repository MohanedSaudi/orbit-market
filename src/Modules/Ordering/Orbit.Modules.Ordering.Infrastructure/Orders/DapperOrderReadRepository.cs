using System.Data.Common;

using Dapper;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Ordering.Application.Orders;
using Orbit.Modules.Ordering.Application.Orders.ListBuyerOrders;
using Orbit.Modules.Ordering.Application.Orders.ListVendorPickList;

namespace Orbit.Modules.Ordering.Infrastructure.Orders;

internal sealed class DapperOrderReadRepository(
    IDbConnectionFactory connectionFactory) : IOrderReadRepository
{
    private const string ListVendorPickListSql = """
        SELECT so.id AS SubOrderId,
               so.order_group_id AS OrderGroupId,
               ol.id AS OrderLineId,
               ol.sku_id AS SkuId,
               ol.sku_code AS SkuCode,
               ol.quantity AS Quantity,
               so.placed_at AS PlacedAt,
               COALESCE(so.confirmed_at, so.placed_at) AS ConfirmedAt
        FROM ordering.sub_orders so
        INNER JOIN ordering.order_lines ol ON ol.sub_order_id = so.id
        WHERE so.store_id = @StoreId
          AND so.status = 'Confirmed'
          AND ol.is_cancelled = FALSE
        ORDER BY so.confirmed_at ASC NULLS LAST, so.placed_at ASC, so.id ASC, ol.id ASC
        LIMIT @Limit;
        """;

    private const string ListBuyerOrdersSql = """
        SELECT so.id AS SubOrderId,
               so.order_group_id AS OrderGroupId,
               so.store_id AS StoreId,
               so.status AS Status,
               so.subtotal_minor_units AS SubtotalMinorUnits,
               so.shipping_fee_minor_units AS ShippingFeeMinorUnits,
               so.total_minor_units AS TotalMinorUnits,
               so.currency_code AS CurrencyCode,
               COUNT(ol.id) FILTER (WHERE ol.is_cancelled = FALSE)::int AS ActiveLineCount,
               COALESCE(SUM(ol.quantity) FILTER (WHERE ol.is_cancelled = FALSE), 0)::int AS TotalItemQuantity,
               so.placed_at AS PlacedAt,
               so.confirmed_at AS ConfirmedAt,
               so.packed_at AS PackedAt,
               so.shipped_at AS ShippedAt,
               so.delivered_at AS DeliveredAt,
               so.cancelled_at AS CancelledAt
        FROM ordering.sub_orders so
        LEFT JOIN ordering.order_lines ol ON ol.sub_order_id = so.id
        WHERE so.buyer_id = @BuyerId
          AND (@Status IS NULL OR so.status = @Status)
        GROUP BY so.id
        ORDER BY so.placed_at DESC, so.id DESC
        LIMIT @Limit;
        """;

    private const string GetOrderTimelineSql = """
        SELECT so.id AS SubOrderId,
               so.order_group_id AS OrderGroupId,
               so.buyer_id AS BuyerId,
               so.store_id AS StoreId,
               so.status AS Status,
               so.placed_at AS PlacedAt,
               so.confirmed_at AS ConfirmedAt,
               so.packed_at AS PackedAt,
               so.shipped_at AS ShippedAt,
               so.delivered_at AS DeliveredAt,
               so.return_window_closes_at AS ReturnWindowClosesAt,
               so.completed_at AS CompletedAt,
               so.cancelled_at AS CancelledAt,
               so.cancellation_reason AS CancellationReason,
               so.shipment_id AS ShipmentId
        FROM ordering.sub_orders so
        WHERE so.id = @SubOrderId
        LIMIT 1;
        """;

    public async Task<IReadOnlyList<VendorPickListLine>> ListVendorPickListAsync(
        Guid storeId,
        int limit,
        CancellationToken cancellationToken)
    {
        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        IEnumerable<PickListRow> rows = await connection.QueryAsync<PickListRow>(
            new CommandDefinition(
                commandText: ListVendorPickListSql,
                parameters: new { StoreId = storeId, Limit = limit },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return
        [
            .. rows.Select(static r => new VendorPickListLine(
                r.SubOrderId,
                r.OrderGroupId,
                r.OrderLineId,
                r.SkuId,
                r.SkuCode,
                r.Quantity,
                r.PlacedAt,
                r.ConfirmedAt)),
        ];
    }

    public async Task<IReadOnlyList<BuyerOrderSummary>> ListBuyerOrdersAsync(
        Guid buyerId,
        string? statusFilter,
        int limit,
        CancellationToken cancellationToken)
    {
        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        IEnumerable<BuyerOrderRow> rows = await connection.QueryAsync<BuyerOrderRow>(
            new CommandDefinition(
                commandText: ListBuyerOrdersSql,
                parameters: new { BuyerId = buyerId, Status = statusFilter, Limit = limit },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return
        [
            .. rows.Select(static r => new BuyerOrderSummary(
                r.SubOrderId,
                r.OrderGroupId,
                r.StoreId,
                r.Status,
                r.SubtotalMinorUnits,
                r.ShippingFeeMinorUnits,
                r.TotalMinorUnits,
                r.CurrencyCode,
                r.ActiveLineCount,
                r.TotalItemQuantity,
                r.PlacedAt,
                r.ConfirmedAt,
                r.PackedAt,
                r.ShippedAt,
                r.DeliveredAt,
                r.CancelledAt)),
        ];
    }

    public async Task<OrderTimelineRecord?> GetOrderTimelineRecordAsync(
        Guid subOrderId,
        CancellationToken cancellationToken)
    {
        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        TimelineRow? row = await connection.QuerySingleOrDefaultAsync<TimelineRow>(
            new CommandDefinition(
                commandText: GetOrderTimelineSql,
                parameters: new { SubOrderId = subOrderId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return row is null
            ? null
            : new OrderTimelineRecord(
                row.SubOrderId,
                row.OrderGroupId,
                row.BuyerId,
                row.StoreId,
                row.Status,
                row.PlacedAt,
                row.ConfirmedAt,
                row.PackedAt,
                row.ShippedAt,
                row.DeliveredAt,
                row.ReturnWindowClosesAt,
                row.CompletedAt,
                row.CancelledAt,
                row.CancellationReason,
                row.ShipmentId);
    }

    private sealed class PickListRow
    {
        public Guid SubOrderId { get; init; }
        public Guid OrderGroupId { get; init; }
        public Guid OrderLineId { get; init; }
        public Guid SkuId { get; init; }
        public string SkuCode { get; init; } = string.Empty;
        public int Quantity { get; init; }
        public DateTimeOffset PlacedAt { get; init; }
        public DateTimeOffset ConfirmedAt { get; init; }
    }

    private sealed class BuyerOrderRow
    {
        public Guid SubOrderId { get; init; }
        public Guid OrderGroupId { get; init; }
        public Guid StoreId { get; init; }
        public string Status { get; init; } = string.Empty;
        public long SubtotalMinorUnits { get; init; }
        public long ShippingFeeMinorUnits { get; init; }
        public long TotalMinorUnits { get; init; }
        public string CurrencyCode { get; init; } = string.Empty;
        public int ActiveLineCount { get; init; }
        public int TotalItemQuantity { get; init; }
        public DateTimeOffset PlacedAt { get; init; }
        public DateTimeOffset? ConfirmedAt { get; init; }
        public DateTimeOffset? PackedAt { get; init; }
        public DateTimeOffset? ShippedAt { get; init; }
        public DateTimeOffset? DeliveredAt { get; init; }
        public DateTimeOffset? CancelledAt { get; init; }
    }

    private sealed class TimelineRow
    {
        public Guid SubOrderId { get; init; }
        public Guid OrderGroupId { get; init; }
        public Guid BuyerId { get; init; }
        public Guid StoreId { get; init; }
        public string Status { get; init; } = string.Empty;
        public DateTimeOffset PlacedAt { get; init; }
        public DateTimeOffset? ConfirmedAt { get; init; }
        public DateTimeOffset? PackedAt { get; init; }
        public DateTimeOffset? ShippedAt { get; init; }
        public DateTimeOffset? DeliveredAt { get; init; }
        public DateTimeOffset? ReturnWindowClosesAt { get; init; }
        public DateTimeOffset? CompletedAt { get; init; }
        public DateTimeOffset? CancelledAt { get; init; }
        public string? CancellationReason { get; init; }
        public Guid? ShipmentId { get; init; }
    }
}
