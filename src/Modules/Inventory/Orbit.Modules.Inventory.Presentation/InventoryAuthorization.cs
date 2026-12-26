using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace Orbit.Modules.Inventory.Presentation;

public static class InventoryAuthorizationExtensions
{
    public static IServiceCollection AddInventoryAuthorization(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddAuthorizationBuilder()
            .AddPolicy(InventoryPolicies.Authenticated, policy => policy.RequireAuthenticatedUser());

        return services;
    }
}
