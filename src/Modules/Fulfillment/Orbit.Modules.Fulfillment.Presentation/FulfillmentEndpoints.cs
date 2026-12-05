using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;

namespace Orbit.Modules.Fulfillment.Presentation;

public static class FulfillmentEndpoints
{
    public const string RoutePrefix = "/api/v1/fulfillment";

    public static IEndpointRouteBuilder MapFulfillmentEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        // Actor-facing shipment and courier webhook endpoints are added in ORB-053.
        // Per AR-04, internal integration/snapshot materialization handlers are never exposed over HTTP.
        _ = endpoints.MapGroup(RoutePrefix);

        return endpoints;
    }
}
