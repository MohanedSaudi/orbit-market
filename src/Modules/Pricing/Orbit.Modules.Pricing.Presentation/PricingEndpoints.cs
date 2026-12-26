using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.Modules.Pricing.Presentation.Coupons;
using Orbit.Modules.Pricing.Presentation.PriceLists;
using Orbit.Modules.Pricing.Presentation.Promotions;

namespace Orbit.Modules.Pricing.Presentation;

public static class PricingPolicies
{
    public const string Authenticated = "Pricing.Authenticated";
    public const string PublicRead = "Pricing.PublicRead";
    public const string StoreMember = "Vendors.StoreMember";
    public const string AdminOnly = "Admin";
}

public static class PricingEndpoints
{
    public static RouteGroupBuilder MapPricingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        RouteGroupBuilder group = endpoints
            .MapGroup("/api/v1/pricing")
            .WithTags("Pricing");

        group.MapSetPrice();
        group.MapGetSkuPrice();
        group.MapPromotionEndpoints();
        group.MapCouponEndpoints();

        return group;
    }
}
