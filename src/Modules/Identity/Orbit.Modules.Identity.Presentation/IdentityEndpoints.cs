using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.Modules.Identity.Presentation.Impersonation;
using Orbit.Modules.Identity.Presentation.Roles;
using Orbit.Modules.Identity.Presentation.Security;
using Orbit.Modules.Identity.Presentation.Sessions;
using Orbit.Modules.Identity.Presentation.UserProfiles;
using Orbit.Modules.Identity.Presentation.Webhooks;

namespace Orbit.Modules.Identity.Presentation;

public static class IdentityPolicies
{
    public const string RegistrationRateLimit = "identity-registration";
    public const string AdminOnly = "Admin";
    public const string SupportImpersonator = "Identity.SupportImpersonator";
}

public static class IdentityEndpoints
{
    public static RouteGroupBuilder MapIdentityEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        RouteGroupBuilder group = endpoints
            .MapGroup("/api/v1/identity")
            .WithTags("Identity")
            .RequireAuthorization();

        group.MapRegisterUserProfile();
        group.MapGetMyProfile();
        group.MapRequestAccountDeletion();
        group.MapListMySessions();
        group.MapRevokeSession();
        group.MapRevokeAllSessions();
        group.MapKeycloakWebhook();
        group.MapBackChannelLogout();

        group.MapGrantRole();
        group.MapRevokeRole();
        group.MapSuspendUser();
        group.MapReinstateUser();
        group.MapGetUserRoles();
        group.MapListSecurityEvents();
        group.MapStartImpersonation();
        group.MapStopImpersonation();

        return group;
    }
}
