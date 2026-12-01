namespace Orbit.Modules.Pricing.Application.Abstractions;

internal interface IPricingOutbox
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
