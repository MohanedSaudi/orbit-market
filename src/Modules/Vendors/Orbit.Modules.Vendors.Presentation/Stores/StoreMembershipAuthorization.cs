using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Presentation.Applications;

namespace Orbit.Modules.Vendors.Presentation.Stores;

internal sealed record StoreMembershipRequirement(bool AllowAdmin) : IAuthorizationRequirement;

internal sealed class StoreMembershipAuthorizationHandler
    : AuthorizationHandler<StoreMembershipRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        StoreMembershipRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requirement);

        if (requirement.AllowAdmin && VendorClaimsHelper.IsAdmin(context.User))
        {
            context.Succeed(requirement);
            return;
        }

        if (context.Resource is not HttpContext httpContext)
        {
            return;
        }

        if (!VendorClaimsHelper.TryGetUserId(context.User, out Guid userId))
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

public static class VendorsAuthorizationExtensions
{
    public static IServiceCollection AddVendorsAuthorization(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IAuthorizationHandler, StoreMembershipAuthorizationHandler>();
        services.AddAuthorizationBuilder()
            .AddPolicy(VendorsPolicies.AdminOnly, policy => policy.RequireRole("Admin"))
            .AddPolicy(VendorsPolicies.StoreOwner, policy =>
                policy.RequireRole("VendorOwner")
                    .AddRequirements(new StoreMembershipRequirement(AllowAdmin: false)))
            .AddPolicy(VendorsPolicies.StoreMember, policy =>
                policy.RequireAuthenticatedUser()
                    .AddRequirements(new StoreMembershipRequirement(AllowAdmin: true)));

        return services;
    }
}
