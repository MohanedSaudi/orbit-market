using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Presentation.Security;
using Orbit.Modules.Reporting.Exports;
using Orbit.Modules.Vendors.Contracts;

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

    public static RouteHandlerBuilder MapDownloadExportEndpoint(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        return group
            .MapGet("/exports/{exportId:guid}", HandleDownloadAsync)
            .WithName("DownloadReportingExport")
            .RequireAuthorization(ReportingPolicies.ExportReport)
            .RequireFailClosedRevocationCheck()
            .Produces(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status403Forbidden)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound);
    }

    private static async Task<IResult> HandleAsync(
        [FromBody] ExportReportHttpRequest request,
        HttpContext httpContext,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        ReportingClaimsHelper.TryGetUserId(httpContext.User, out Guid actorUserId);

        ExportReportRequest command = new(
            request.Dataset,
            request.Format,
            request.FromDate,
            request.ToDate,
            request.StoreId,
            request.CurrencyCode,
            actorUserId,
            ReportingClaimsHelper.IsAdmin(httpContext.User),
            ReportingClaimsHelper.IsFinance(httpContext.User),
            ReportingClaimsHelper.IsVendor(httpContext.User));

        Result<ExportReportResponse> result = await dispatcher
            .SendAsync(command, cancellationToken)
            .ConfigureAwait(false);

        if (result.IsFailure)
        {
            return ReportingClaimsHelper.Problem(result.Error, httpContext);
        }

        return Results.Accepted($"/api/v1/reporting/exports/{result.Value.ExportId:D}", result.Value);
    }

    private static async Task<IResult> HandleDownloadAsync(
        Guid exportId,
        HttpContext httpContext,
        [FromServices] IExportArtifactStore artifactStore,
        [FromServices] IVendorsApi vendorsApi,
        CancellationToken cancellationToken)
    {
        ExportArtifact? artifact = await artifactStore.GetAsync(exportId, cancellationToken).ConfigureAwait(false);
        if (artifact is null)
        {
            return ReportingClaimsHelper.Problem(
                Error.NotFound("Reporting.ExportNotFound", $"Reporting export '{exportId:D}' was not found."),
                httpContext);
        }

        ReportingClaimsHelper.TryGetUserId(httpContext.User, out Guid actorUserId);

        Result authResult = await ReportingExportAuthorizer
            .AuthorizeAsync(
                artifact.Dataset,
                artifact.StoreId,
                actorUserId,
                ReportingClaimsHelper.IsAdmin(httpContext.User),
                ReportingClaimsHelper.IsFinance(httpContext.User),
                ReportingClaimsHelper.IsVendor(httpContext.User),
                vendorsApi,
                cancellationToken)
            .ConfigureAwait(false);
        if (authResult.IsFailure)
        {
            return ReportingClaimsHelper.Problem(authResult.Error, httpContext);
        }

        return Results.File(artifact.Content, artifact.ContentType, artifact.FileName);
    }
}
