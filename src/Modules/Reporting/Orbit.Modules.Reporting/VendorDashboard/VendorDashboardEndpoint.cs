using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Reporting.VendorDashboard;

internal static class VendorDashboardEndpoint
{
    public static RouteHandlerBuilder MapVendorDashboardEndpoint(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        return group
            .MapGet("/vendors/{storeId:guid}/dashboard", HandleAsync)
            .WithName("GetVendorDashboard")
            .RequireAuthorization(ReportingPolicies.VendorDashboard)
            .Produces<VendorDashboardResponse>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status403Forbidden);
    }

    private static async Task<IResult> HandleAsync(
        Guid storeId,
        [FromQuery] DateOnly? fromDate,
        [FromQuery] DateOnly? toDate,
        [FromQuery] string? currency,
        HttpContext httpContext,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        string currencyCode = string.IsNullOrWhiteSpace(currency) ? Currency.Egp.Code : currency.Trim();

        Result<VendorDashboardResponse> result = await dispatcher
            .SendAsync(new VendorDashboardRequest(storeId, fromDate, toDate, currencyCode), cancellationToken)
            .ConfigureAwait(false);

        return result.IsFailure
            ? ReportingClaimsHelper.Problem(result.Error, httpContext)
            : Results.Ok(result.Value);
    }
}
