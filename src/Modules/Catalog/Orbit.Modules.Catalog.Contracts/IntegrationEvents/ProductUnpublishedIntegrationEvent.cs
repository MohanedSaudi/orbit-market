namespace Orbit.Modules.Catalog.Contracts.IntegrationEvents;

public sealed record ProductUnpublishedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ProductId,
    Guid StoreId,
    string Reason,
    IReadOnlyList<Guid> VariantIds);
