using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Identity.Application.Roles.GetUserRoles;

internal sealed record GetUserRolesQuery(Guid UserId) : IQuery<GetUserRolesResponse>;
