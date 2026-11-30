using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.UserProfiles.GetMyProfile;

namespace Orbit.Modules.Identity.Presentation.UserProfiles;

internal static class GetMyProfileEndpoint
{
    public static RouteHandlerBuilder MapGetMyProfile(this RouteGroupBuilder group) =>
        group.MapGet("/profiles/me", HandleAsync)
            .RequireAuthorization()
            .WithName("GetMyProfile")
            .Produces<GetMyProfileResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

    private static async Task<IResult> HandleAsync(
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        string? subjectId = user.FindFirst("sub")?.Value
            ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        if (string.IsNullOrWhiteSpace(subjectId))
        {
            return Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                Error.Unauthorized("Identity.Unauthenticated", "Authenticated subject claim is missing."),
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
        }

        Result<GetMyProfileResponse> result = await dispatcher
            .SendAsync(new GetMyProfileQuery(subjectId), cancellationToken)
            .ConfigureAwait(false);

        return result.Match(
            onSuccess: profile => Results.Ok(profile),
            onFailure: error => Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path)));
    }
}
