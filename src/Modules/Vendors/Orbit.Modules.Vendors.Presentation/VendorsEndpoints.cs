using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.Modules.Vendors.Presentation.Applications;

namespace Orbit.Modules.Vendors.Presentation;

public static class VendorsPolicies
{
    public const string AdminOnly = "Admin";
}

public static class VendorsEndpoints
{
    public static RouteGroupBuilder MapVendorsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        RouteGroupBuilder group = endpoints
            .MapGroup("/api/v1/vendors")
            .WithTags("Vendors")
            .RequireAuthorization();

        group.MapSubmitVendorApplication();
        group.MapGetApplication();
        group.MapListPendingApplications();
        group.MapApproveApplication();
        group.MapRejectApplication();

        return group;
    }
}
