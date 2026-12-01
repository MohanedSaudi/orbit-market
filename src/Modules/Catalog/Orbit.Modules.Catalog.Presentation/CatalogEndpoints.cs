using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Orbit.Modules.Catalog.Presentation;

public static class CatalogPolicies
{
    public const string AdminOnly = "Admin";
    public const string StoreMember = "Vendors.StoreMember";
    public const string PublicRead = "Catalog.PublicRead";
}

public static class CatalogEndpoints
{
    public static RouteGroupBuilder MapCatalogEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        RouteGroupBuilder group = endpoints
            .MapGroup("/api/v1/catalog")
            .WithTags("Catalog")
            .RequireAuthorization();

        return group;
    }
}
