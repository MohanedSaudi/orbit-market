using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Persistence;

namespace Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;

/// <summary>DI registration helpers for Orbit's in-house RabbitMQ consumer host and scoped transaction infrastructure.</summary>
public static class MessagingConsumerServiceCollectionExtensions
{
    /// <summary>
    /// Registers the per-delivery scoped transaction accessor (<see cref="IConsumerTransactionAccessor"/>)
    /// and ambient outbox metadata context (<see cref="IOutboxContext"/>).
    /// </summary>
    public static IServiceCollection AddOrbitConsumerScopedServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<ConsumerTransactionAccessor>();
        services.AddScoped<IConsumerTransactionAccessor>(sp => sp.GetRequiredService<ConsumerTransactionAccessor>());
        services.AddScoped<ConsumerOutboxContext>();
        services.AddScoped<IOutboxContext>(sp => sp.GetRequiredService<ConsumerOutboxContext>());
        services.AddScoped<ConsumerPostCommitScheduler>();
        services.AddScoped<IConsumerPostCommitScheduler>(sp => sp.GetRequiredService<ConsumerPostCommitScheduler>());

        return services;
    }

    /// <summary>
    /// Registers <see cref="RabbitMqConsumerHost"/>, its options, queue registrations, and scoped transaction services.
    /// </summary>
    public static IServiceCollection AddOrbitRabbitMqConsumer(
        this IServiceCollection services,
        RabbitMqConsumerOptions consumerOptions,
        Action<IntegrationEventTypeRegistry>? configureEventTypes = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(consumerOptions);
        consumerOptions.Validate();

        services.AddOrbitConsumerScopedServices();
        services.AddSingleton(consumerOptions);

        if (configureEventTypes is not null)
        {
            ServiceDescriptor? existingDescriptor = services.FirstOrDefault(
                static d => d.ServiceType == typeof(IntegrationEventTypeRegistry));

            if (existingDescriptor?.ImplementationInstance is IntegrationEventTypeRegistry existingInstance)
            {
                configureEventTypes(existingInstance);
            }
            else if (existingDescriptor?.ImplementationFactory is not null)
            {
                Func<IServiceProvider, object> previousFactory = existingDescriptor.ImplementationFactory;
                int index = services.IndexOf(existingDescriptor);
                services[index] = ServiceDescriptor.Describe(
                    typeof(IntegrationEventTypeRegistry),
                    sp =>
                    {
                        var registry = (IntegrationEventTypeRegistry)previousFactory(sp);
                        configureEventTypes(registry);
                        return registry;
                    },
                    existingDescriptor.Lifetime);
            }
            else if (existingDescriptor?.ImplementationType is not null)
            {
                Type implementationType = existingDescriptor.ImplementationType;
                int index = services.IndexOf(existingDescriptor);
                services[index] = ServiceDescriptor.Describe(
                    typeof(IntegrationEventTypeRegistry),
                    sp =>
                    {
                        var registry = (IntegrationEventTypeRegistry)ActivatorUtilities.CreateInstance(sp, implementationType);
                        configureEventTypes(registry);
                        return registry;
                    },
                    existingDescriptor.Lifetime);
            }
            else
            {
                services.AddSingleton(_ =>
                {
                    var registry = new IntegrationEventTypeRegistry();
                    configureEventTypes(registry);
                    return registry;
                });
            }
        }
        else
        {
            services.TryAddSingleton<IntegrationEventTypeRegistry>();
        }

        services.TryAddSingleton<IIntegrationEventTypeRegistry>(sp => sp.GetRequiredService<IntegrationEventTypeRegistry>());

        services.AddHostedService<RabbitMqConsumerHost>();
        return services;
    }

    public static IServiceCollection AddOrbitConsumerQueue(
        this IServiceCollection services,
        ConsumerQueueRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(registration);

        services.AddSingleton(registration);
        return services;
    }
}
