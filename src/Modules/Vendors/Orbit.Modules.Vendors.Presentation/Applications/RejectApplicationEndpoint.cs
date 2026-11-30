using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Application.Applications.RejectApplication;

namespace Orbit.Modules.Vendors.Presentation.Applications;

internal static class RejectApplicationEndpoint
{
    public static RouteHandlerBuilder MapRejectApplication(this RouteGroupBuilder group) =>
        group.MapPost("/applications/{applicationId:guid}/reject", HandleAsync)
            .RequireAuthorization(VendorsPolicies.AdminOnly)
            .WithName("RejectVendorApplication")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

    private static async Task<IResult> HandleAsync(
        Guid applicationId,
        RejectApplicationRequest request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!VendorClaimsHelper.TryGetUserId(user, out Guid reviewerUserId))
        {
            return VendorClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result result = await dispatcher
            .SendAsync(new RejectApplicationCommand(applicationId, reviewerUserId, request.Reason), cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.NoContent()
            : Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                result.Error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
    }
}
