namespace Orbit.Modules.Catalog.Contracts.IntegrationEvents;

public sealed record ProductRejectedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ProductId,
    Guid StoreId,
    Guid ReviewerUserId,
    string Reason);
