namespace Orbit.Modules.Vendors.Application.Abstractions;

internal interface IVendorsOutbox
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
