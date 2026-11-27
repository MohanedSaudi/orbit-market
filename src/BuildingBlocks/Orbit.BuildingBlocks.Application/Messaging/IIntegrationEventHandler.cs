using System.Diagnostics.CodeAnalysis;

namespace Orbit.BuildingBlocks.Application.Messaging;

/// <summary>
/// Handles a deserialized cross-module integration event inside the consumer host's single PostgreSQL transaction.
/// Handlers must not independently commit, roll back, or dispose the ambient consumer transaction.
/// </summary>
[SuppressMessage(
    "Naming",
    "CA1711:Identifiers should not have incorrect suffix",
    Justification = "IIntegrationEventHandler<TEvent> is mandated by the Orbit messaging specification (ORB-007).")]
public interface IIntegrationEventHandler<TEvent>
    where TEvent : class
{
    Task HandleAsync(ConsumeContext<TEvent> context, CancellationToken cancellationToken);
}
