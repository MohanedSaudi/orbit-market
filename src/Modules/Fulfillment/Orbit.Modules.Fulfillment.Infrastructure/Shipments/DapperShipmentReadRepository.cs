using System.Data.Common;

using Dapper;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Fulfillment.Application.Abstractions;

namespace Orbit.Modules.Fulfillment.Infrastructure.Shipments;

internal sealed class DapperShipmentReadRepository(
    IDbConnectionFactory connectionFactory) : IShipmentReadRepository
{
    private const string GetShipmentSql = """
        SELECT s.id AS ShipmentId,
               s.sub_order_id AS SubOrderId,
               s.store_id AS StoreId,
               ps.buyer_id AS BuyerId,
               s.direction AS Direction,
               s.status AS Status,
               s.carrier_code AS CarrierCode,
               s.tracking_number AS TrackingNumber,
               s.created_at AS CreatedAt,
               s.updated_at AS UpdatedAt,
               s.delivered_at AS DeliveredAt,
               s.failed_at AS FailedAt
        FROM fulfillment.shipments s
        LEFT JOIN fulfillment.pending_shipments ps ON ps.sub_order_id = s.sub_order_id
        WHERE s.id = @ShipmentId
        LIMIT 1;
        """;

    private const string GetTrackingEventsSql = """
        SELECT external_event_id AS ExternalEventId,
               reported_status AS ReportedStatus,
               location AS Location,
               description AS Description,
               occurred_at AS OccurredAt,
               recorded_at AS RecordedAt
        FROM fulfillment.shipment_tracking_events
        WHERE shipment_id = @ShipmentId
        ORDER BY occurred_at ASC, recorded_at ASC;
        """;

    private const string ListVendorShipmentsSql = """
        SELECT id AS ShipmentId,
               sub_order_id AS SubOrderId,
               store_id AS StoreId,
               direction AS Direction,
               status AS Status,
               carrier_code AS CarrierCode,
               tracking_number AS TrackingNumber,
               created_at AS CreatedAt,
               updated_at AS UpdatedAt,
               delivered_at AS DeliveredAt,
               failed_at AS FailedAt
        FROM fulfillment.shipments
        WHERE store_id = @StoreId
          AND (@Status IS NULL OR status = @Status)
        ORDER BY created_at DESC, id DESC
        LIMIT @Limit;
        """;

    public async Task<ShipmentTrackingRecord?> GetTrackingAsync(
        Guid shipmentId,
        CancellationToken cancellationToken)
    {
        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        ShipmentHeaderRow? header = await connection.QuerySingleOrDefaultAsync<ShipmentHeaderRow>(
            new CommandDefinition(
                commandText: GetShipmentSql,
                parameters: new { ShipmentId = shipmentId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        if (header is null)
        {
            return null;
        }

        IEnumerable<TrackingEventRow> events = await connection.QueryAsync<TrackingEventRow>(
            new CommandDefinition(
                commandText: GetTrackingEventsSql,
                parameters: new { ShipmentId = shipmentId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return new ShipmentTrackingRecord(
            header.ShipmentId,
            header.SubOrderId,
            header.StoreId,
            header.BuyerId,
            header.Direction,
            header.Status,
            header.CarrierCode,
            header.TrackingNumber,
            header.CreatedAt,
            header.UpdatedAt,
            header.DeliveredAt,
            header.FailedAt,
            [.. events.Select(static e => new ShipmentTrackingEventRecord(
                e.ExternalEventId,
                e.ReportedStatus,
                e.Location,
                e.Description,
                e.OccurredAt,
                e.RecordedAt))]);
    }

    public async Task<IReadOnlyList<VendorShipmentSummary>> ListVendorShipmentsAsync(
        Guid storeId,
        string? statusFilter,
        int limit,
        CancellationToken cancellationToken)
    {
        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        IEnumerable<VendorShipmentRow> rows = await connection.QueryAsync<VendorShipmentRow>(
            new CommandDefinition(
                commandText: ListVendorShipmentsSql,
                parameters: new { StoreId = storeId, Status = statusFilter, Limit = limit },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return
        [
            .. rows.Select(static r => new VendorShipmentSummary(
                r.ShipmentId,
                r.SubOrderId,
                r.StoreId,
                r.Direction,
                r.Status,
                r.CarrierCode,
                r.TrackingNumber,
                r.CreatedAt,
                r.UpdatedAt,
                r.DeliveredAt,
                r.FailedAt)),
        ];
    }

    private sealed class ShipmentHeaderRow
    {
        public Guid ShipmentId { get; init; }
        public Guid SubOrderId { get; init; }
        public Guid StoreId { get; init; }
        public Guid? BuyerId { get; init; }
        public string Direction { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;
        public string CarrierCode { get; init; } = string.Empty;
        public string TrackingNumber { get; init; } = string.Empty;
        public DateTimeOffset CreatedAt { get; init; }
        public DateTimeOffset UpdatedAt { get; init; }
        public DateTimeOffset? DeliveredAt { get; init; }
        public DateTimeOffset? FailedAt { get; init; }
    }

    private sealed class TrackingEventRow
    {
        public string ExternalEventId { get; init; } = string.Empty;
        public string ReportedStatus { get; init; } = string.Empty;
        public string? Location { get; init; }
        public string? Description { get; init; }
        public DateTimeOffset OccurredAt { get; init; }
        public DateTimeOffset RecordedAt { get; init; }
    }

    private sealed class VendorShipmentRow
    {
        public Guid ShipmentId { get; init; }
        public Guid SubOrderId { get; init; }
        public Guid StoreId { get; init; }
        public string Direction { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;
        public string CarrierCode { get; init; } = string.Empty;
        public string TrackingNumber { get; init; } = string.Empty;
        public DateTimeOffset CreatedAt { get; init; }
        public DateTimeOffset UpdatedAt { get; init; }
        public DateTimeOffset? DeliveredAt { get; init; }
        public DateTimeOffset? FailedAt { get; init; }
    }
}
