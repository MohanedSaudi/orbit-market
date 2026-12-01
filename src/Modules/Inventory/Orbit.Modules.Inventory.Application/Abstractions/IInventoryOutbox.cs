namespace Orbit.Modules.Inventory.Application.Abstractions;

internal interface IInventoryOutbox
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
