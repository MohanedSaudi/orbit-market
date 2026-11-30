using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Sessions.ListMySessions;

namespace Orbit.Modules.Identity.Presentation.Sessions;

internal static class ListMySessionsEndpoint
{
    public static RouteHandlerBuilder MapListMySessions(this RouteGroupBuilder group) =>
        group.MapGet("/sessions", HandleAsync)
            .RequireAuthorization()
            .WithName("ListMySessions")
            .Produces<ListMySessionsResponse>(StatusCodes.Status200OK)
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

        Result<ListMySessionsResponse> result = await dispatcher
            .SendAsync(new ListMySessionsQuery(subjectId), cancellationToken)
            .ConfigureAwait(false);

        return result.Match(
            onSuccess: response => Results.Ok(response),
            onFailure: error => Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path)));
    }
}
