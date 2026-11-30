using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Roles.RevokeRole;

namespace Orbit.Modules.Identity.Presentation.Roles;

internal static class RevokeRoleEndpoint
{
    public static RouteHandlerBuilder MapRevokeRole(this RouteGroupBuilder group) =>
        group.MapDelete("/users/{userId:guid}/roles/{roleName}", HandleAsync)
            .RequireAuthorization(IdentityPolicies.AdminOnly)
            .WithName("RevokeRole")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

    private static async Task<IResult> HandleAsync(
        Guid userId,
        string roleName,
        [FromBody] RevokeRoleRequest request,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        Result result = await dispatcher
            .SendAsync(new RevokeRoleCommand(userId, roleName, request.Reason), cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.NoContent()
            : Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                result.Error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
    }
}
