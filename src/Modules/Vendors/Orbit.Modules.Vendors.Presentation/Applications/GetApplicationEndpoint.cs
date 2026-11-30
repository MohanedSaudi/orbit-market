using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Application.Applications.GetApplication;
using Orbit.Modules.Vendors.Contracts.Dtos;

namespace Orbit.Modules.Vendors.Presentation.Applications;

internal static class GetApplicationEndpoint
{
    public static RouteHandlerBuilder MapGetApplication(this RouteGroupBuilder group) =>
        group.MapGet("/applications/{applicationId:guid}", HandleAsync)
            .RequireAuthorization()
            .WithName("GetVendorApplication")
            .Produces<VendorApplicationDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

    private static async Task<IResult> HandleAsync(
        Guid applicationId,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!VendorClaimsHelper.TryGetUserId(user, out Guid userId))
        {
            return VendorClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<VendorApplicationDto> result = await dispatcher
            .SendAsync(
                new GetApplicationQuery(applicationId, userId, VendorClaimsHelper.IsAdmin(user)),
                cancellationToken)
            .ConfigureAwait(false);

        return result.Match(
            onSuccess: dto => Results.Ok(dto),
            onFailure: error => Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path)));
    }
}
