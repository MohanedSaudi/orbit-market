using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.Modules.Vendors.Presentation.Applications;
using Orbit.Modules.Vendors.Presentation.Plans;
using Orbit.Modules.Vendors.Presentation.Stores;

namespace Orbit.Modules.Vendors.Presentation;

public static class VendorsPolicies
{
    public const string AdminOnly = "Admin";
    public const string StoreOwner = "Vendors.StoreOwner";
    public const string StoreMember = "Vendors.StoreMember";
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

        group.MapGetStore();
        group.MapUpdateStoreProfile();
        group.MapInviteStaff();
        group.MapAcceptInvitation();
        group.MapRemoveStaff();
        group.MapSuspendStore();
        group.MapReinstateStore();
        group.MapGetVendorTierPlan();
        group.MapSubscribeProPlan();

        return group;
    }
}
