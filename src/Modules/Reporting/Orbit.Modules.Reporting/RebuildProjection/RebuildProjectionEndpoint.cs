using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Reporting.RebuildProjection;

internal static class RebuildProjectionEndpoint
{
    public static RouteHandlerBuilder MapRebuildProjectionEndpoint(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        return group
            .MapPost("/projections/rebuild", HandleAsync)
            .WithName("RebuildReportingProjection")
            .RequireAuthorization(ReportingPolicies.RebuildProjection)
            .Produces<RebuildProjectionResponse>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status403Forbidden);
    }

    private static async Task<IResult> HandleAsync(
        RebuildProjectionRequest request,
        HttpContext httpContext,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        Result<RebuildProjectionResponse> result = await dispatcher
            .SendAsync(request, cancellationToken)
            .ConfigureAwait(false);

        return result.IsFailure
            ? ReportingClaimsHelper.Problem(result.Error, httpContext)
            : Results.Ok(result.Value);
    }
}
