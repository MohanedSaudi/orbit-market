using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.Observability;
using Orbit.Modules.Identity.Domain.Roles.Events;

namespace Orbit.Modules.Identity.Application.Roles.DomainEventHandlers;

internal sealed class RoleGrantedDomainEventHandler(
    ILogger<RoleGrantedDomainEventHandler> logger) : INotificationHandler<DomainEventNotification<RoleGrantedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<RoleGrantedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        cancellationToken.ThrowIfCancellationRequested();

        RoleGrantedDomainEvent domainEvent = notification.DomainEvent;
        IdentityLog.RoleGranted(logger, domainEvent.UserId.Value, domainEvent.RoleName);
        return Task.CompletedTask;
    }
}
