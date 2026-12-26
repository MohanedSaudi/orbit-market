using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace Orbit.Modules.Pricing.Presentation;

public static class PricingAuthorizationExtensions
{
    public static IServiceCollection AddPricingAuthorization(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddAuthorizationBuilder()
            .AddPolicy(PricingPolicies.Authenticated, policy => policy.RequireAuthenticatedUser())
            .AddPolicy(PricingPolicies.PublicRead, policy => policy.RequireAssertion(_ => true));

        return services;
    }
}
