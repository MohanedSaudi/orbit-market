using System.Reflection;

using FluentValidation;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Orbit.BuildingBlocks.Application.Authorization;
using Orbit.BuildingBlocks.Application.Caching;
using Orbit.BuildingBlocks.Application.Exceptions;
using Orbit.BuildingBlocks.Application.Idempotency;
using Orbit.BuildingBlocks.Application.Logging;
using Orbit.BuildingBlocks.Application.Tracing;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Application.Validation;

namespace Orbit.BuildingBlocks.Application.Messaging;

public sealed class DispatcherOptions
{
    private readonly List<Assembly> _assemblies = [];
    private readonly List<Type> _openBehaviors = [];

    /// <summary>Lifetime of scanned handlers, validators, authorizers and pipeline behaviors.</summary>
    public ServiceLifetime Lifetime { get; set; } = ServiceLifetime.Transient;

    internal IReadOnlyList<Assembly> Assemblies => _assemblies;

    internal IReadOnlyList<Type> OpenBehaviors => _openBehaviors;

    internal Type NotificationPublisherType { get; private set; } = typeof(SequentialNotificationPublisher);

    public DispatcherOptions RegisterServicesFromAssembly(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        if (!_assemblies.Contains(assembly))
        {
            _assemblies.Add(assembly);
        }

        return this;
    }

    public DispatcherOptions RegisterServicesFromAssemblyContaining<TMarker>() =>
        RegisterServicesFromAssembly(typeof(TMarker).Assembly);

    /// <summary>Appends an open generic behavior. It runs after the built-in behaviors, just before the handler.</summary>
    public DispatcherOptions AddOpenBehavior(Type openBehaviorType)
    {
        ArgumentNullException.ThrowIfNull(openBehaviorType);
        var isOpenBehavior = openBehaviorType.IsGenericTypeDefinition
            && Array.Exists(
                openBehaviorType.GetInterfaces(),
                static type => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IPipelineBehavior<,>));
        if (!isOpenBehavior)
        {
            throw new ArgumentException(
                $"'{openBehaviorType.Name}' must be an open generic type implementing IPipelineBehavior<,>.",
                nameof(openBehaviorType));
        }

        _openBehaviors.Add(openBehaviorType);
        return this;
    }

    public DispatcherOptions UseNotificationPublisher(Type publisherType)
    {
        ArgumentNullException.ThrowIfNull(publisherType);
        if (publisherType.IsAbstract || !typeof(INotificationPublisher).IsAssignableFrom(publisherType))
        {
            throw new ArgumentException(
                $"'{publisherType.Name}' must be a concrete {nameof(INotificationPublisher)}.", nameof(publisherType));
        }

        NotificationPublisherType = publisherType;
        return this;
    }

    public DispatcherOptions UseParallelNotificationPublisher() =>
        UseNotificationPublisher(typeof(ParallelNotificationPublisher));
}

public static class DispatcherServiceCollectionExtensions
{
    // Mandated order (docs/spec/01-architecture-rules.md). Generic constraints filter each behavior per request:
    // commands get Tracing, Logging, ExceptionHandling, Authorization, Validation, Idempotency, UnitOfWork;
    // queries get Tracing, ExceptionHandling, Authorization, Validation, Caching.
    private static readonly Type[] BuiltInBehaviors =
    [
        typeof(TracingBehavior<,>),
        typeof(LoggingBehavior<,>),
        typeof(ExceptionHandlingBehavior<,>),
        typeof(AuthorizationBehavior<,>),
        typeof(ValidationBehavior<,>),
        typeof(IdempotencyBehavior<,>),
        typeof(CachingBehavior<,>),
        typeof(UnitOfWorkBehavior<,>)
    ];

    private static readonly Type[] MultiRegistrationContracts =
    [
        typeof(INotificationHandler<>),
        typeof(IValidator<>),
        typeof(IRequestAuthorizer<>)
    ];

    public static IServiceCollection AddOrbitDispatcher(this IServiceCollection services, Action<DispatcherOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new DispatcherOptions();
        configure(options);

        services.AddLogging();
        services.AddMetrics();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<DispatcherCache>();
        services.TryAddSingleton<DispatcherInstrumentation>();
        services.TryAddSingleton<IUnitOfWorkResolver, ModuleUnitOfWorkResolver>();
        services.TryAddScoped<IUnitOfWorkRollbackHooks, UnitOfWorkRollbackHooks>();
        services.TryAddSingleton(typeof(INotificationPublisher), options.NotificationPublisherType);
        services.TryAddTransient<IDispatcher, Dispatcher>();

        foreach (var behavior in BuiltInBehaviors.Concat(options.OpenBehaviors))
        {
            services.TryAddEnumerable(ServiceDescriptor.Describe(typeof(IPipelineBehavior<,>), behavior, options.Lifetime));
        }

        foreach (var assembly in options.Assemblies)
        {
            RegisterFromAssembly(services, assembly, options.Lifetime);
        }

        return services;
    }

    private static void RegisterFromAssembly(IServiceCollection services, Assembly assembly, ServiceLifetime lifetime)
    {
        foreach (var type in LoadableTypes(assembly))
        {
            if (type.IsAbstract || type.IsInterface || type.IsGenericTypeDefinition)
            {
                continue;
            }

            foreach (var contract in type.GetInterfaces().Where(static contract => contract.IsGenericType))
            {
                var definition = contract.GetGenericTypeDefinition();
                if (definition == typeof(IRequestHandler<,>))
                {
                    AddRequestHandler(services, contract, type, lifetime);
                }
                else if (Array.IndexOf(MultiRegistrationContracts, definition) >= 0)
                {
                    services.TryAddEnumerable(ServiceDescriptor.Describe(contract, type, lifetime));
                }
            }
        }
    }

    private static void AddRequestHandler(IServiceCollection services, Type contract, Type implementation, ServiceLifetime lifetime)
    {
        var existing = services.FirstOrDefault(descriptor => !descriptor.IsKeyedService && descriptor.ServiceType == contract);
        if (existing is null)
        {
            services.Add(ServiceDescriptor.Describe(contract, implementation, lifetime));
            return;
        }

        if (existing.ImplementationType != implementation)
        {
            throw new InvalidOperationException(
                $"Request '{contract.GenericTypeArguments[0].Name}' already has a handler; '{implementation.Name}' "
                + "cannot be registered. A request must have exactly one handler.");
        }
    }

    private static IEnumerable<Type> LoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            return exception.Types.OfType<Type>();
        }
    }
}
