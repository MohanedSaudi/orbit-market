using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Orbit.BuildingBlocks.Infrastructure.Persistence;

namespace Orbit.Worker.Outbox;

/// <summary>DI registration helpers for Orbit's transactional outbox polling worker.</summary>
public static class OutboxWorkerServiceCollectionExtensions
{
    public static IServiceCollection AddOrbitOutboxPublisherWorker(
        this IServiceCollection services,
        OutboxPublisherOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(options);
        services.TryAddSingleton<OutboxBatchProcessor>();
        services.AddHostedService<OutboxPublisherWorker>();

        return services;
    }

    public static IServiceCollection AddOutboxSchema(
        this IServiceCollection services,
        string module,
        string schema,
        Func<IServiceProvider, IDbConnectionFactory> connectionFactoryResolver)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(connectionFactoryResolver);

        services.AddSingleton(sp => new OutboxSchemaRegistration(module, schema, connectionFactoryResolver(sp)));
        return services;
    }
}
