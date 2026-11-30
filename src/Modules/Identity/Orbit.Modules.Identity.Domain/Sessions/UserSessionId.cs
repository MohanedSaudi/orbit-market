using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Identity.Domain.Sessions;

internal sealed record UserSessionId(Guid Value) : StronglyTypedId(Value)
{
    public static UserSessionId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static UserSessionId From(Guid value) => new(value);
}
