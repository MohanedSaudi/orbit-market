using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.UserProfiles.RequestAccountDeletion;
using Orbit.Modules.Identity.Presentation.Sessions;

namespace Orbit.Modules.Identity.Presentation.UserProfiles;

internal static class RequestAccountDeletionEndpoint
{
    public static RouteHandlerBuilder MapRequestAccountDeletion(this RouteGroupBuilder group) =>
        group.MapPost("/profiles/me/deletion-request", HandleAsync)
            .RequireAuthorization()
            .WithName("RequestAccountDeletion")
            .Produces<RequestAccountDeletionResponse>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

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

        Result<RequestAccountDeletionResponse> result = await dispatcher
            .SendAsync(new RequestAccountDeletionCommand(subjectId), cancellationToken)
            .ConfigureAwait(false);

        return result.Match(
            onSuccess: response => Results.Accepted(uri: null, value: response),
            onFailure: error => Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path)));
    }
}
