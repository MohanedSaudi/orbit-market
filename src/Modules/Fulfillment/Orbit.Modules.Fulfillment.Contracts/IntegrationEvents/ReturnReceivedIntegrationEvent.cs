namespace Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;

public sealed record ReturnReceivedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ShipmentId,
    Guid SubOrderId,
    Guid StoreId,
    DateTimeOffset ReceivedAt);
