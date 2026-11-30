using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Orbit.Modules.Vendors.Presentation;

public static class VendorsEndpoints
{
    public static RouteGroupBuilder MapVendorsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        return endpoints
            .MapGroup("/api/v1/vendors")
            .WithTags("Vendors")
            .RequireAuthorization();
    }
}
