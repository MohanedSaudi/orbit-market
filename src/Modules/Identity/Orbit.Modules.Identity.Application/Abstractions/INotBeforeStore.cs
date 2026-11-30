namespace Orbit.Modules.Identity.Application.Abstractions;

internal interface INotBeforeStore
{
    Task SetNotBeforeAsync(
        string keycloakSubjectId,
        DateTimeOffset notBeforeUtc,
        TimeSpan ttl,
        CancellationToken cancellationToken);

    Task<DateTimeOffset?> GetNotBeforeAsync(
        string keycloakSubjectId,
        CancellationToken cancellationToken);
}
