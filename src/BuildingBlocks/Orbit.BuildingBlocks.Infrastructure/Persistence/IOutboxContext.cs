namespace Orbit.BuildingBlocks.Infrastructure.Persistence;

/// <summary>Ambient messaging metadata attached to outbox rows created during <see cref="ModuleDbContextBase.SaveChangesAsync"/>.</summary>
public interface IOutboxContext
{
    string? CorrelationId { get; }

    string? CausationId { get; }

    string? TraceParent { get; }
}
