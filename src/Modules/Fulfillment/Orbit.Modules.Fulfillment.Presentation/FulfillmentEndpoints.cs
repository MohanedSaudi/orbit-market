using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

using Orbit.Modules.Fulfillment.Presentation.Shipments;
using Orbit.Modules.Fulfillment.Presentation.Webhooks;

namespace Orbit.Modules.Fulfillment.Presentation;

public static class FulfillmentPolicies
{
    public const string Authenticated = "Fulfillment.Authenticated";
    public const string AdminOnly = "Admin";
}

public static class FulfillmentAuthorizationExtensions
{
    public static IServiceCollection AddFulfillmentAuthorization(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddAuthorizationBuilder()
            .AddPolicy(FulfillmentPolicies.Authenticated, policy => policy.RequireAuthenticatedUser())
            .AddPolicy(FulfillmentPolicies.AdminOnly, policy => policy.RequireRole("Admin"));

        return services;
    }
}

public static class FulfillmentEndpoints
{
    public const string RoutePrefix = "/api/v1/fulfillment";

    public static IEndpointRouteBuilder MapFulfillmentEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        // Per AR-04, internal integration/snapshot materialization handlers are never exposed over HTTP.
        RouteGroupBuilder group = endpoints
            .MapGroup(RoutePrefix)
            .WithTags("Fulfillment");

        group.MapShipmentEndpoints();
        group.MapCourierWebhookEndpoint();

        return endpoints;
    }
}
