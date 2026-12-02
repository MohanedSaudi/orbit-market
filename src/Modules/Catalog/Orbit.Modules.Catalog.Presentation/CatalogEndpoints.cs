using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.Modules.Catalog.Presentation.Categories;
using Orbit.Modules.Catalog.Presentation.Products;

namespace Orbit.Modules.Catalog.Presentation;

public static class CatalogPolicies
{
    public const string AdminOnly = "Admin";
    public const string Moderator = "Catalog.Moderator";
    public const string StoreMember = "Vendors.StoreMember";
    public const string Authenticated = "Catalog.Authenticated";
    public const string PublicRead = "Catalog.PublicRead";
}

public static class CatalogEndpoints
{
    public static RouteGroupBuilder MapCatalogEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        RouteGroupBuilder group = endpoints
            .MapGroup("/api/v1/catalog")
            .WithTags("Catalog");

        group.MapCreateCategory();
        group.MapUpdateAttributeTemplate();
        group.MapGetCategoryTree();

        group.MapCreateProductDraft();
        group.MapUpdateProduct();
        group.MapSubmitProduct();
        group.MapApproveProduct();
        group.MapRejectProduct();
        group.MapUnpublishProduct();
        group.MapGetProduct();
        group.MapListVendorProducts();
        group.MapSearchListings();
        group.MapGetListingDetails();

        return group;
    }
}
