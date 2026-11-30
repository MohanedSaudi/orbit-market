using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Roles.GetUserRoles;

namespace Orbit.Modules.Identity.Presentation.Roles;

internal static class GetUserRolesEndpoint
{
    public static RouteHandlerBuilder MapGetUserRoles(this RouteGroupBuilder group) =>
        group.MapGet("/users/{userId:guid}/roles", HandleAsync)
            .RequireAuthorization(IdentityPolicies.AdminOnly)
            .WithName("GetUserRoles")
            .Produces<GetUserRolesResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

    private static async Task<IResult> HandleAsync(
        Guid userId,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        Result<GetUserRolesResponse> result = await dispatcher
            .SendAsync(new GetUserRolesQuery(userId), cancellationToken)
            .ConfigureAwait(false);

        return result.Match(
            onSuccess: roles => Results.Ok(roles),
            onFailure: error => Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path)));
    }
}
