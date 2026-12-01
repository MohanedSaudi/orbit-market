using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Orbit.Modules.Inventory.Presentation;

public static class InventoryPolicies
{
    public const string StoreMember = "Vendors.StoreMember";
    public const string AdminOnly = "Admin";
}

public static class InventoryEndpoints
{
    public static RouteGroupBuilder MapInventoryEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        // Per AR-04, internal reservation/stock-creation/expiry commands are never exposed as HTTP endpoints.
        return endpoints
            .MapGroup("/api/v1/inventory")
            .WithTags("Inventory");
    }
}
