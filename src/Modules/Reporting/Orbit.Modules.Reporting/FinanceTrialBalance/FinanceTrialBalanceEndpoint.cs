using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Presentation.Security;

namespace Orbit.Modules.Reporting.FinanceTrialBalance;

internal static class FinanceTrialBalanceEndpoint
{
    public static RouteHandlerBuilder MapFinanceTrialBalanceEndpoint(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        return group
            .MapGet("/finance/trial-balance", HandleAsync)
            .WithName("GetReportingFinanceTrialBalance")
            .RequireAuthorization(ReportingPolicies.FinanceTrialBalance)
            .RequireFailClosedRevocationCheck()
            .Produces<FinanceTrialBalanceResponse>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status403Forbidden)
            .Produces<ProblemDetails>(StatusCodes.Status503ServiceUnavailable);
    }

    private static async Task<IResult> HandleAsync(
        [FromQuery] DateTimeOffset? asOf,
        [FromQuery] string? currency,
        HttpContext httpContext,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        string currencyCode = string.IsNullOrWhiteSpace(currency) ? Currency.Egp.Code : currency.Trim();

        Result<FinanceTrialBalanceResponse> result = await dispatcher
            .SendAsync(new FinanceTrialBalanceRequest(asOf, currencyCode), cancellationToken)
            .ConfigureAwait(false);

        if (result.IsFailure)
        {
            return ReportingClaimsHelper.Problem(result.Error, httpContext);
        }

        httpContext.Response.Headers.CacheControl = "no-store";
        return Results.Ok(result.Value);
    }
}
