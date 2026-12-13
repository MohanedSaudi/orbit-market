using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

using Orbit.Modules.Ordering.Presentation.Carts;
using Orbit.Modules.Ordering.Presentation.Checkout;
using Orbit.Modules.Ordering.Presentation.Orders;
using Orbit.Modules.Ordering.Presentation.Returns;

namespace Orbit.Modules.Ordering.Presentation;

public static class OrderingPolicies
{
    public const string Authenticated = "Ordering.Authenticated";
    public const string GuestOrBuyer = "Ordering.GuestOrBuyer";
    public const string StoreMember = "Vendors.StoreMember";
    public const string AdminOnly = "Admin";
}

public static class OrderingAuthorizationExtensions
{
    public static IServiceCollection AddOrderingAuthorization(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddAuthorizationBuilder()
            .AddPolicy(OrderingPolicies.Authenticated, policy => policy.RequireAuthenticatedUser())
            .AddPolicy(OrderingPolicies.GuestOrBuyer, policy => policy.RequireAssertion(_ => true))
            .AddPolicy(OrderingPolicies.AdminOnly, policy => policy.RequireRole("Admin"));

        return services;
    }
}

public static class OrderingEndpoints
{
    public static RouteGroupBuilder MapOrderingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        // Per AR-04, internal saga and job commands (including ExpireCarts) are never exposed over HTTP.
        RouteGroupBuilder group = endpoints
            .MapGroup("/api/v1/ordering")
            .WithTags("Ordering");

        group.MapCartEndpoints();
        group.MapCheckoutEndpoints();
        group.MapOrderEndpoints();
        group.MapReturnEndpoints();

        return group;
    }
}
