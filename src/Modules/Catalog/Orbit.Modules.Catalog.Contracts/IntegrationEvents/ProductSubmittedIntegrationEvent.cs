namespace Orbit.Modules.Catalog.Contracts.IntegrationEvents;

public sealed record ProductSubmittedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ProductId,
    Guid StoreId,
    Guid CategoryId,
    string TitleAr,
    string TitleEn);
