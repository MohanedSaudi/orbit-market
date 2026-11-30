using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.Observability;
using Orbit.Modules.Identity.Domain.Roles.Events;

namespace Orbit.Modules.Identity.Application.Roles.DomainEventHandlers;

internal sealed class RoleRevokedDomainEventHandler(
    ILogger<RoleRevokedDomainEventHandler> logger) : INotificationHandler<DomainEventNotification<RoleRevokedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<RoleRevokedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        cancellationToken.ThrowIfCancellationRequested();

        RoleRevokedDomainEvent domainEvent = notification.DomainEvent;
        IdentityLog.RoleRevoked(logger, domainEvent.UserId.Value, domainEvent.RoleName, domainEvent.Reason);
        return Task.CompletedTask;
    }
}
