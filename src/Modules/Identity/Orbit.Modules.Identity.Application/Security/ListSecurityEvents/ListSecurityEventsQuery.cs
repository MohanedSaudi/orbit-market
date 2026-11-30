using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Identity.Application.Security.ListSecurityEvents;

internal sealed record ListSecurityEventsQuery(
    Guid? UserId = null,
    string? EventType = null,
    int PageSize = 50,
    DateTimeOffset? CursorOccurredAt = null,
    Guid? CursorId = null) : IQuery<ListSecurityEventsResponse>;
