using System.Diagnostics;
using System.Security.Claims;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Reporting.AdminDashboard;
using Orbit.Modules.Reporting.ExportReport;
using Orbit.Modules.Reporting.FinanceTrialBalance;
using Orbit.Modules.Reporting.RebuildProjection;
using Orbit.Modules.Reporting.VendorDashboard;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Reporting;

public static class ReportingPolicies
{
    public const string VendorDashboard = "Reporting.VendorDashboard";
    public const string AdminDashboard = "Reporting.AdminDashboard";
    public const string FinanceTrialBalance = "Reporting.FinanceTrialBalance";
    public const string RebuildProjection = "Reporting.RebuildProjection";
    public const string ExportReport = "Reporting.ExportReport";
}

internal static class ReportingClaimsHelper
{
    public static bool TryGetUserId(ClaimsPrincipal user, out Guid userId)
    {
        string? raw = user.FindFirst("user_id")?.Value
            ?? user.FindFirst("sub")?.Value
            ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        return Guid.TryParse(raw, out userId) && userId != Guid.Empty;
    }

    public static bool IsAdmin(ClaimsPrincipal user) => user.IsInRole("Admin");

    public static bool IsFinance(ClaimsPrincipal user) => user.IsInRole("Finance");

    public static bool IsVendor(ClaimsPrincipal user) =>
        user.IsInRole("VendorOwner") || user.IsInRole("VendorStaff");

    public static IResult Problem(Error error, HttpContext httpContext) =>
        Results.Problem(ProblemDetailsMapper.ToProblemDetails(
            error,
            traceId: Activity.Current?.TraceId.ToString() ?? httpContext.TraceIdentifier,
            instance: httpContext.Request.Path));
}

internal sealed record ReportingStoreMembershipRequirement(bool AllowAdmin) : IAuthorizationRequirement;

internal sealed class ReportingStoreMembershipAuthorizationHandler
    : AuthorizationHandler<ReportingStoreMembershipRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        ReportingStoreMembershipRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requirement);

        if (requirement.AllowAdmin && ReportingClaimsHelper.IsAdmin(context.User))
        {
            context.Succeed(requirement);
            return;
        }

        if (context.Resource is not HttpContext httpContext)
        {
            return;
        }

        if (!ReportingClaimsHelper.TryGetUserId(context.User, out Guid userId))
        {
            return;
        }

        string? rawStoreId = httpContext.GetRouteValue("storeId")?.ToString();
        if (!Guid.TryParse(rawStoreId, out Guid storeId) || storeId == Guid.Empty)
        {
            return;
        }

        IVendorsApi vendorsApi = httpContext.RequestServices.GetRequiredService<IVendorsApi>();
        bool isMember = await vendorsApi
            .IsStoreMemberAsync(storeId, userId, httpContext.RequestAborted)
            .ConfigureAwait(false);

        if (isMember)
        {
            context.Succeed(requirement);
        }
    }
}

public static class ReportingAuthorizationExtensions
{
    public static IServiceCollection AddReportingAuthorization(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IAuthorizationHandler, ReportingStoreMembershipAuthorizationHandler>();
        services.AddAuthorizationBuilder()
            .AddPolicy(ReportingPolicies.VendorDashboard, policy =>
                policy.RequireAuthenticatedUser()
                    .RequireRole("VendorOwner", "VendorStaff", "Admin")
                    .AddRequirements(new ReportingStoreMembershipRequirement(AllowAdmin: true)))
            .AddPolicy(ReportingPolicies.AdminDashboard, policy =>
                policy.RequireAuthenticatedUser().RequireRole("Admin"))
            .AddPolicy(ReportingPolicies.FinanceTrialBalance, policy =>
                policy.RequireAuthenticatedUser().RequireRole("Finance", "Admin"))
            .AddPolicy(ReportingPolicies.RebuildProjection, policy =>
                policy.RequireAuthenticatedUser().RequireRole("Admin"))
            .AddPolicy(ReportingPolicies.ExportReport, policy =>
                policy.RequireAuthenticatedUser().RequireRole("VendorOwner", "VendorStaff", "Finance", "Admin"));

        return services;
    }
}

public static class ReportingEndpoints
{
    public static RouteGroupBuilder MapReportingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        RouteGroupBuilder group = endpoints
            .MapGroup("/api/v1/reporting")
            .WithTags("Reporting");

        group.MapVendorDashboardEndpoint();
        group.MapAdminDashboardEndpoint();
        group.MapFinanceTrialBalanceEndpoint();
        group.MapRebuildProjectionEndpoint();
        group.MapExportReportEndpoint();
        group.MapDownloadExportEndpoint();

        return group;
    }
}
