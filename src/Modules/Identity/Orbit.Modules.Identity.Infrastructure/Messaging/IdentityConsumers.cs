using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.Modules.Identity.Application.IntegrationEventHandlers;
using Orbit.Modules.Identity.Infrastructure.Persistence;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Identity.Infrastructure.Messaging;

public static class IdentityConsumers
{
    public const string VendorsQueueName = "identity.on-vendors";

    public static IServiceCollection AddIdentityConsumers(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IIntegrationEventHandler<VendorApprovedIntegrationEvent>, OnVendorApprovedHandler>();
        services.AddScoped<IIntegrationEventHandler<StaffInvitedIntegrationEvent>, OnStaffInvitedHandler>();

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<IdentityDbContext>(
            queueName: VendorsQueueName,
            consumerModule: IdentityModule.ModuleName,
            schema: IdentityModule.SchemaName,
            publisherModule: "vendors",
            routingKeys:
            [
                VendorEventTypes.VendorApproved,
                VendorEventTypes.StaffInvited
            ]));

        return services;
    }

    public static IntegrationEventTypeRegistry RegisterIdentityConsumedEvents(
        this IntegrationEventTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Register<VendorApprovedIntegrationEvent>(VendorEventTypes.VendorApproved, version: 1);
        registry.Register<StaffInvitedIntegrationEvent>(VendorEventTypes.StaffInvited, version: 1);

        return registry;
    }
}
