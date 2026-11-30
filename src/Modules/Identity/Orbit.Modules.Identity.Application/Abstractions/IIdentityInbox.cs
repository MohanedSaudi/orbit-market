namespace Orbit.Modules.Identity.Application.Abstractions;

internal interface IIdentityInbox
{
    Task<bool> TryAcquireAsync(
        Guid eventId,
        string eventType,
        DateTimeOffset occurredAt,
        string aggregateId,
        string payloadJson,
        CancellationToken cancellationToken);
}
