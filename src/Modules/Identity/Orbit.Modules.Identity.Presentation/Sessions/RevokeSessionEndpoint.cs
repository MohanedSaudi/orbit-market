using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Sessions.RevokeSession;

namespace Orbit.Modules.Identity.Presentation.Sessions;

internal static class RevokeSessionEndpoint
{
    public static RouteHandlerBuilder MapRevokeSession(this RouteGroupBuilder group) =>
        group.MapDelete("/sessions/{sessionId:guid}", HandleAsync)
            .RequireAuthorization()
            .WithName("RevokeSession")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

    private static async Task<IResult> HandleAsync(
        Guid sessionId,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        string? subjectId = SessionClaimsHelper.GetSubjectId(user);
        if (string.IsNullOrWhiteSpace(subjectId))
        {
            return SessionClaimsHelper.MissingSubjectProblem(httpContext);
        }

        string? reason = await SessionClaimsHelper
            .TryReadReasonAsync(httpContext, cancellationToken)
            .ConfigureAwait(false);

        Result result = await dispatcher
            .SendAsync(new RevokeSessionCommand(subjectId, sessionId, reason), cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.NoContent()
            : Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                result.Error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
    }
}
