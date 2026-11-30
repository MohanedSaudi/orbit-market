using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Roles.GrantRole;

namespace Orbit.Modules.Identity.Presentation.Roles;

internal static class GrantRoleEndpoint
{
    public static RouteHandlerBuilder MapGrantRole(this RouteGroupBuilder group) =>
        group.MapPost("/users/{userId:guid}/roles", HandleAsync)
            .RequireAuthorization(IdentityPolicies.AdminOnly)
            .WithName("GrantRole")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

    private static async Task<IResult> HandleAsync(
        Guid userId,
        GrantRoleRequest request,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        Result result = await dispatcher
            .SendAsync(new GrantRoleCommand(userId, request.RoleName), cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.NoContent()
            : Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                result.Error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
    }
}
