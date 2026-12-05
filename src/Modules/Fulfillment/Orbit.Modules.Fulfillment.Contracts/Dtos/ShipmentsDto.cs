namespace Orbit.Modules.Fulfillment.Contracts.Dtos;

public sealed record ShippingAddressDto(
    string RecipientName,
    string Phone,
    string Line1,
    string? Line2,
    string City,
    string GovernorateCode,
    string? PostalCode,
    string CountryCode);

public sealed record PendingShipmentDto(
    Guid PendingShipmentId,
    Guid SubOrderId,
    Guid OrderGroupId,
    Guid BuyerId,
    Guid StoreId,
    ShippingAddressDto ShippingAddress,
    DateTimeOffset ConfirmedAt,
    DateTimeOffset MaterializedAt,
    Guid? BookedShipmentId);

public sealed record ShipmentTrackingEventDto(
    string ExternalEventId,
    string ReportedStatus,
    string? Location,
    string? Description,
    DateTimeOffset OccurredAt,
    DateTimeOffset RecordedAt);

public sealed record ShipmentDto(
    Guid ShipmentId,
    Guid SubOrderId,
    Guid StoreId,
    string Direction,
    string Status,
    string CarrierCode,
    string TrackingNumber,
    DateTimeOffset CreatedAt,
    DateTimeOffset? DeliveredAt,
    IReadOnlyList<ShipmentTrackingEventDto> TrackingEvents);
