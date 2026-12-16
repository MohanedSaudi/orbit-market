using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Presentation.Security;

namespace Orbit.Modules.Reporting.ExportReport;

internal static class ExportReportEndpoint
{
    public static RouteHandlerBuilder MapExportReportEndpoint(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        return group
            .MapPost("/exports", HandleAsync)
            .WithName("ScheduleReportingExport")
            .RequireAuthorization(ReportingPolicies.ExportReport)
            .RequireFailClosedRevocationCheck()
            .Produces<ExportReportResponse>(StatusCodes.Status202Accepted)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status403Forbidden);
    }

    private static async Task<IResult> HandleAsync(
        [FromBody] ExportReportRequest request,
        HttpContext httpContext,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        Result<ExportReportResponse> result = await dispatcher
            .SendAsync(request, cancellationToken)
            .ConfigureAwait(false);

        if (result.IsFailure)
        {
            return ReportingClaimsHelper.Problem(result.Error, httpContext);
        }

        return Results.Accepted($"/api/v1/reporting/exports/{result.Value.ExportId:D}", result.Value);
    }
}
