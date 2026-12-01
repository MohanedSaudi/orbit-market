using System.Security.Claims;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Catalog.Presentation;

internal static class CatalogClaimsHelper
{
    public static bool TryGetUserId(ClaimsPrincipal user, out Guid userId)
    {
        string? raw = user.FindFirst("user_id")?.Value
            ?? user.FindFirst("sub")?.Value
            ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        return Guid.TryParse(raw, out userId) && userId != Guid.Empty;
    }

    public static bool IsModeratorOrAdmin(ClaimsPrincipal user) =>
        user.IsInRole("Admin") || user.IsInRole("Moderator");

    public static IResult UnauthenticatedProblem(HttpContext httpContext) =>
        Results.Problem(ProblemDetailsMapper.ToProblemDetails(
            Error.Unauthorized("Catalog.Unauthenticated", "Authenticated user identifier claim is missing or invalid."),
            traceId: httpContext.TraceIdentifier,
            instance: httpContext.Request.Path));
}

internal sealed record CatalogStoreMembershipRequirement(bool AllowModeratorOrAdmin) : IAuthorizationRequirement;

internal sealed class CatalogStoreMembershipAuthorizationHandler
    : AuthorizationHandler<CatalogStoreMembershipRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        CatalogStoreMembershipRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requirement);

        if (requirement.AllowModeratorOrAdmin && CatalogClaimsHelper.IsModeratorOrAdmin(context.User))
        {
            context.Succeed(requirement);
            return;
        }

        if (context.Resource is not HttpContext httpContext)
        {
            return;
        }

        if (!CatalogClaimsHelper.TryGetUserId(context.User, out Guid userId))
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

public static class CatalogAuthorizationExtensions
{
    public static IServiceCollection AddCatalogAuthorization(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IAuthorizationHandler, CatalogStoreMembershipAuthorizationHandler>();
        services.AddAuthorizationBuilder()
            .AddPolicy(CatalogPolicies.AdminOnly, policy => policy.RequireRole("Admin"))
            .AddPolicy(CatalogPolicies.Moderator, policy => policy.RequireRole("Admin", "Moderator"))
            .AddPolicy(CatalogPolicies.StoreMember, policy =>
                policy.RequireAuthenticatedUser()
                    .AddRequirements(new CatalogStoreMembershipRequirement(AllowModeratorOrAdmin: true)))
            .AddPolicy(CatalogPolicies.Authenticated, policy => policy.RequireAuthenticatedUser())
            .AddPolicy(CatalogPolicies.PublicRead, policy => policy.RequireAssertion(_ => true));

        return services;
    }
}
