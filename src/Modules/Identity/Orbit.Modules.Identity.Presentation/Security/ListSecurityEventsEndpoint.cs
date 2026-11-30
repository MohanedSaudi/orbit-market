using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Security.ListSecurityEvents;

namespace Orbit.Modules.Identity.Presentation.Security;

internal static class ListSecurityEventsEndpoint
{
    public static RouteHandlerBuilder MapListSecurityEvents(this RouteGroupBuilder group) =>
        group.MapGet("/security-events", HandleAsync)
            .RequireAuthorization(IdentityPolicies.AdminOnly)
            .WithName("ListSecurityEvents")
            .Produces<ListSecurityEventsResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

    private static async Task<IResult> HandleAsync(
        Guid? userId,
        string? eventType,
        int? pageSize,
        DateTimeOffset? cursorOccurredAt,
        Guid? cursorId,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        ListSecurityEventsQuery query = new(
            UserId: userId,
            EventType: eventType,
            PageSize: pageSize ?? 50,
            CursorOccurredAt: cursorOccurredAt,
            CursorId: cursorId);

        Result<ListSecurityEventsResponse> result = await dispatcher
            .SendAsync(query, cancellationToken)
            .ConfigureAwait(false);

        return result.Match(
            onSuccess: response => Results.Ok(response),
            onFailure: error => Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path)));
    }
}
