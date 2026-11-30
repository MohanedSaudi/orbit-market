using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Identity.Domain.Security;

internal sealed record SecurityIncidentId(Guid Value) : StronglyTypedId(Value)
{
    public static SecurityIncidentId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static SecurityIncidentId From(Guid value) => new(value);
}
