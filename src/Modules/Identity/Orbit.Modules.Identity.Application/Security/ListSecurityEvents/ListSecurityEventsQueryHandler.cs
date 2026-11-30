using System.Diagnostics;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.Observability;

namespace Orbit.Modules.Identity.Application.Security.ListSecurityEvents;

internal sealed class ListSecurityEventsQueryHandler(
    ISecurityEventReadRepository readRepository) : IQueryHandler<ListSecurityEventsQuery, ListSecurityEventsResponse>
{
    public async Task<Result<ListSecurityEventsResponse>> HandleAsync(
        ListSecurityEventsQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = IdentityTelemetry.ActivitySource.StartActivity("identity.list_security_events");

        string? normalizedEventType = string.IsNullOrWhiteSpace(request.EventType)
            ? null
            : request.EventType.Trim();

        SecurityEventPage page = await readRepository
            .ListAsync(
                request.UserId,
                normalizedEventType,
                request.PageSize,
                request.CursorOccurredAt,
                request.CursorId,
                cancellationToken)
            .ConfigureAwait(false);

        return Result.Success(new ListSecurityEventsResponse(
            page.Items,
            page.NextCursorOccurredAt,
            page.NextCursorId,
            page.HasMore));
    }
}
