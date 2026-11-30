using Orbit.Modules.Identity.Contracts.Dtos;

namespace Orbit.Modules.Identity.Application.Security.ListSecurityEvents;

internal sealed record ListSecurityEventsResponse(
    IReadOnlyList<SecurityIncidentDto> Items,
    DateTimeOffset? NextCursorOccurredAt,
    Guid? NextCursorId,
    bool HasMore);
