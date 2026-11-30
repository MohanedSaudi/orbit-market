using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Application.Applications.ListPendingApplications;
using Orbit.Modules.Vendors.Contracts.Dtos;

namespace Orbit.Modules.Vendors.Presentation.Applications;

internal static class ListPendingApplicationsEndpoint
{
    public static RouteHandlerBuilder MapListPendingApplications(this RouteGroupBuilder group) =>
        group.MapGet("/applications/pending", HandleAsync)
            .RequireAuthorization(VendorsPolicies.AdminOnly)
            .WithName("ListPendingVendorApplications")
            .Produces<IReadOnlyList<VendorApplicationDto>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

    private static async Task<IResult> HandleAsync(
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken,
        int limit = 50,
        DateTimeOffset? cursorCreatedAt = null,
        Guid? cursorId = null)
    {
        Result<IReadOnlyList<VendorApplicationDto>> result = await dispatcher
            .SendAsync(new ListPendingApplicationsQuery(limit, cursorCreatedAt, cursorId), cancellationToken)
            .ConfigureAwait(false);

        return result.Match(
            onSuccess: items => Results.Ok(items),
            onFailure: error => Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path)));
    }
}
