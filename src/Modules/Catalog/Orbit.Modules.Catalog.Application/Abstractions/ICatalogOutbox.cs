namespace Orbit.Modules.Catalog.Application.Abstractions;

internal interface ICatalogOutbox
{
    Task EnqueueAsync<TEvent>(
        Guid eventId,
        string eventType,
        int version,
        DateTimeOffset occurredAt,
        string aggregateId,
        long aggregateVersion,
        TEvent payload,
        CancellationToken cancellationToken)
        where TEvent : class;
}
