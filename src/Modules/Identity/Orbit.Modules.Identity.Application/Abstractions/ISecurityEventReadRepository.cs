using Orbit.Modules.Identity.Contracts.Dtos;

namespace Orbit.Modules.Identity.Application.Abstractions;

internal sealed record SecurityEventPage(
    IReadOnlyList<SecurityIncidentDto> Items,
    DateTimeOffset? NextCursorOccurredAt,
    Guid? NextCursorId,
    bool HasMore);

internal interface ISecurityEventReadRepository
{
    Task<SecurityEventPage> ListAsync(
        Guid? userId,
        string? eventType,
        int pageSize,
        DateTimeOffset? cursorOccurredAt,
        Guid? cursorId,
        CancellationToken cancellationToken);
}
