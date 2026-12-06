using System.Diagnostics;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Presentation.Security;
using Orbit.Modules.Payments.Application.Reconciliation.GetReconciliationReport;
using Orbit.Modules.Payments.Contracts.Dtos;

namespace Orbit.Modules.Payments.Presentation.Reconciliation;

internal static class GetReconciliationReportEndpoint
{
    public static RouteHandlerBuilder MapGetReconciliationReportEndpoint(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        return group
            .MapGet("/reconciliation", HandleAsync)
            .WithName("GetReconciliationReport")
            .RequireAuthorization(PaymentsPolicies.FinanceOfficer)
            .RequireFailClosedRevocationCheck()
            .Produces<ReconciliationRunDto>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status403Forbidden)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status503ServiceUnavailable);
    }

    private static async Task<IResult> HandleAsync(
        [FromQuery] DateOnly? reportDate,
        [FromQuery] string? currency,
        [FromQuery] string? provider,
        HttpContext httpContext,
        IDispatcher dispatcher,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        DateOnly effectiveDate = reportDate ?? DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime).AddDays(-1);
        string currencyCode = string.IsNullOrWhiteSpace(currency) ? Currency.Egp.Code : currency.Trim();

        Result<ReconciliationRunDto> result = await dispatcher
            .SendAsync(new GetReconciliationReportQuery(effectiveDate, currencyCode, provider), cancellationToken)
            .ConfigureAwait(false);

        if (result.IsFailure)
        {
            return Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                result.Error,
                traceId: Activity.Current?.TraceId.ToString() ?? httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
        }

        httpContext.Response.Headers.CacheControl = "no-store";
        return Results.Ok(result.Value);
    }
}
