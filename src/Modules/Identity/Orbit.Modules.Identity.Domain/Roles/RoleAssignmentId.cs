using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Identity.Domain.Roles;

internal sealed record RoleAssignmentId(Guid Value) : StronglyTypedId(Value)
{
    public static RoleAssignmentId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static RoleAssignmentId From(Guid value) => new(value);
}
