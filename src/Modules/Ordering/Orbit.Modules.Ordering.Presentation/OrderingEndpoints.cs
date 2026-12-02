using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Orbit.Modules.Ordering.Presentation;

public static class OrderingPolicies
{
    public const string Authenticated = "Ordering.Authenticated";
    public const string StoreMember = "Vendors.StoreMember";
    public const string AdminOnly = "Admin";
}

public static class OrderingEndpoints
{
    public static RouteGroupBuilder MapOrderingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        RouteGroupBuilder group = endpoints
            .MapGroup("/api/v1/ordering")
            .WithTags("Ordering");

        return group;
    }
}
