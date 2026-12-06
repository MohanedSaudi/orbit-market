namespace Orbit.Modules.Fulfillment.Application.Abstractions;

internal sealed record ShipmentTrackingEventRecord(
    string ExternalEventId,
    string ReportedStatus,
    string? Location,
    string? Description,
    DateTimeOffset OccurredAt,
    DateTimeOffset RecordedAt);

internal sealed record ShipmentTrackingRecord(
    Guid ShipmentId,
    Guid SubOrderId,
    Guid StoreId,
    Guid? BuyerId,
    string Direction,
    string Status,
    string CarrierCode,
    string TrackingNumber,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? DeliveredAt,
    DateTimeOffset? FailedAt,
    IReadOnlyList<ShipmentTrackingEventRecord> Events);

internal sealed record VendorShipmentSummary(
    Guid ShipmentId,
    Guid SubOrderId,
    Guid StoreId,
    string Direction,
    string Status,
    string CarrierCode,
    string TrackingNumber,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? DeliveredAt,
    DateTimeOffset? FailedAt);

internal interface IShipmentReadRepository
{
    Task<ShipmentTrackingRecord?> GetTrackingAsync(Guid shipmentId, CancellationToken cancellationToken);

    Task<IReadOnlyList<VendorShipmentSummary>> ListVendorShipmentsAsync(
        Guid storeId,
        string? statusFilter,
        int limit,
        CancellationToken cancellationToken);
}
