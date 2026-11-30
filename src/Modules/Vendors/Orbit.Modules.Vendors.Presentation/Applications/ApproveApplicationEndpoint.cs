using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Application.Applications.ApproveApplication;

namespace Orbit.Modules.Vendors.Presentation.Applications;

internal static class ApproveApplicationEndpoint
{
    public static RouteHandlerBuilder MapApproveApplication(this RouteGroupBuilder group) =>
        group.MapPost("/applications/{applicationId:guid}/approve", HandleAsync)
            .RequireAuthorization(VendorsPolicies.AdminOnly)
            .WithName("ApproveVendorApplication")
            .Produces<ApproveApplicationResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

    private static async Task<IResult> HandleAsync(
        Guid applicationId,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!VendorClaimsHelper.TryGetUserId(user, out Guid reviewerUserId))
        {
            return VendorClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<Guid> result = await dispatcher
            .SendAsync(new ApproveApplicationCommand(applicationId, reviewerUserId), cancellationToken)
            .ConfigureAwait(false);

        return result.Match(
            onSuccess: storeId => Results.Ok(new ApproveApplicationResponse(storeId)),
            onFailure: error => Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path)));
    }
}
