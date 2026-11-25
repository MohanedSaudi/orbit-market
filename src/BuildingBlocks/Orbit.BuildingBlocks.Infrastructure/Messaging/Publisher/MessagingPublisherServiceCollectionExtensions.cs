using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;

/// <summary>DI registration helpers for Orbit's in-house RabbitMQ publisher and topology provisioner.</summary>
public static class MessagingPublisherServiceCollectionExtensions
{
    public static IServiceCollection AddOrbitRabbitMqPublisher(
        this IServiceCollection services,
        RabbitMqOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(options);
        services.TryAddSingleton<IRoutingKeyResolver, DefaultRoutingKeyResolver>();
        services.TryAddSingleton<IIntegrationEventEnvelopeSerializer, SystemTextJsonEnvelopeSerializer>();
        services.TryAddSingleton<IRabbitMqConnectionProvider, RabbitMqConnectionProvider>();
        services.TryAddSingleton<RabbitMqTopologyInitializer>();
        services.TryAddSingleton<RabbitMqEventPublisher>();
        services.TryAddSingleton<IPublishEndpoint>(sp => sp.GetRequiredService<RabbitMqEventPublisher>());

        return services;
    }
}
