using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Identity.Domain.UserProfiles;

internal sealed record UserId(Guid Value) : StronglyTypedId(Value)
{
    public static UserId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static UserId From(Guid value) => new(value);
}
