using Hangfire.Dashboard;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Orbit.Worker.Jobs;

/// <summary>
/// Fail-closed Hangfire dashboard authorization filter requiring an authenticated user
/// that satisfies the configured ASP.NET Core authorization policy (default <c>Admin</c>).
/// Never permits anonymous or unverified local-only requests.
/// </summary>
public sealed class AdminPolicyDashboardAuthorizationFilter : IDashboardAsyncAuthorizationFilter
{
    private readonly string _policyName;

    public AdminPolicyDashboardAuthorizationFilter(string policyName = HangfireJobOptions.DefaultDashboardPolicy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(policyName);
        _policyName = policyName;
    }

    public async Task<bool> AuthorizeAsync(DashboardContext context)
    {
        if (context is not AspNetCoreDashboardContext aspNetContext)
        {
            return false;
        }

        HttpContext httpContext = aspNetContext.HttpContext;
        if (httpContext.User.Identity?.IsAuthenticated != true)
        {
            return false;
        }

        IAuthorizationService? authorizationService = httpContext.RequestServices.GetService<IAuthorizationService>();
        if (authorizationService is null)
        {
            return false;
        }

        AuthorizationResult result = await authorizationService
            .AuthorizeAsync(httpContext.User, resource: null, _policyName)
            .ConfigureAwait(false);

        return result.Succeeded;
    }
}
