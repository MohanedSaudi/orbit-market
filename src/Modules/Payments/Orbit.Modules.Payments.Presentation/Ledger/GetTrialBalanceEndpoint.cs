using System.Diagnostics;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Presentation.Security;
using Orbit.Modules.Payments.Application.Ledger.GetTrialBalance;
using Orbit.Modules.Payments.Contracts.Dtos;

namespace Orbit.Modules.Payments.Presentation.Ledger;

internal static class GetTrialBalanceEndpoint
{
    public static RouteHandlerBuilder MapGetTrialBalanceEndpoint(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        return group
            .MapGet("/ledger/trial-balance", HandleAsync)
            .WithName("GetLedgerTrialBalance")
            .RequireAuthorization(PaymentsPolicies.FinanceOfficer)
            .RequireFailClosedRevocationCheck()
            .Produces<TrialBalanceDto>(StatusCodes.Status200OK)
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

        Result<TrialBalanceDto> result = await dispatcher
            .SendAsync(new GetTrialBalanceQuery(asOf ?? default, currencyCode), cancellationToken)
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
