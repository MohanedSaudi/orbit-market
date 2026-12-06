using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Reporting.AdminDashboard;

internal static class AdminDashboardEndpoint
{
    public static RouteHandlerBuilder MapAdminDashboardEndpoint(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        return group
            .MapGet("/admin/dashboard", HandleAsync)
            .WithName("GetAdminDashboard")
            .RequireAuthorization(ReportingPolicies.AdminDashboard)
            .Produces<AdminDashboardResponse>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status403Forbidden);
    }

    private static async Task<IResult> HandleAsync(
        [FromQuery] DateOnly? fromDate,
        [FromQuery] DateOnly? toDate,
        [FromQuery] string? currency,
        HttpContext httpContext,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        string? currencyCode = string.IsNullOrWhiteSpace(currency) ? null : currency.Trim();

        Result<AdminDashboardResponse> result = await dispatcher
            .SendAsync(new AdminDashboardRequest(fromDate, toDate, currencyCode), cancellationToken)
            .ConfigureAwait(false);

        return result.IsFailure
            ? ReportingClaimsHelper.Problem(result.Error, httpContext)
            : Results.Ok(result.Value);
    }
}
