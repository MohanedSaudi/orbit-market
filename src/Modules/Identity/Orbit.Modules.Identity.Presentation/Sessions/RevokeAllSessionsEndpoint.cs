using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Sessions.RevokeAllSessions;

namespace Orbit.Modules.Identity.Presentation.Sessions;

internal static class RevokeAllSessionsEndpoint
{
    public static RouteHandlerBuilder MapRevokeAllSessions(this RouteGroupBuilder group) =>
        group.MapPost("/sessions/revoke-all", HandleAsync)
            .RequireAuthorization()
            .WithName("RevokeAllSessions")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

    private static async Task<IResult> HandleAsync(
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
            .SendAsync(new RevokeAllSessionsCommand(subjectId, reason), cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.NoContent()
            : Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                result.Error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
    }
}
