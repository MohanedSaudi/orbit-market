using System.Collections.Concurrent;

using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Tracing;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.BuildingBlocks.Application.Messaging;

internal sealed class Dispatcher(
    IServiceProvider serviceProvider,
    DispatcherCache cache,
    INotificationPublisher publisher,
    DispatcherInstrumentation instrumentation) : IDispatcher
{
    public Task<TResponse> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken)
        where TResponse : Result
    {
        ArgumentNullException.ThrowIfNull(request);
        var handler = (RequestHandlerWrapper<TResponse>)cache.GetRequestHandler(request.GetType());
        return handler.HandleAsync(request, serviceProvider, cancellationToken);
    }

    public Task<Result> SendAsync(object request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return cache.GetRequestHandler(request.GetType()).HandleUntypedAsync(request, serviceProvider, cancellationToken);
    }

    public Task PublishAsync<TNotification>(TNotification notification, CancellationToken cancellationToken)
        where TNotification : INotification
    {
        ArgumentNullException.ThrowIfNull(notification);
        return PublishCoreAsync(notification, cancellationToken);
    }

    public Task PublishAsync(object notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        return notification is INotification typed
            ? PublishCoreAsync(typed, cancellationToken)
            : throw new ArgumentException(
                $"'{notification.GetType().Name}' does not implement {nameof(INotification)}.", nameof(notification));
    }

    private async Task PublishCoreAsync(INotification notification, CancellationToken cancellationToken)
    {
        var notificationType = notification.GetType();
        var handler = cache.GetNotificationHandler(notificationType);
        using var activity = instrumentation.StartActivity(notificationType.Name, "notification");
        try
        {
            await handler.HandleAsync(notification, serviceProvider, publisher, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (DispatcherInstrumentation.RecordException(activity, exception))
        {
            throw;
        }
    }
}

/// <summary>Singleton cache of closed generic wrappers so reflection runs once per request type.</summary>
internal sealed class DispatcherCache
{
    private readonly ConcurrentDictionary<Type, RequestHandlerWrapper> _requestHandlers = new();
    private readonly ConcurrentDictionary<Type, NotificationHandlerWrapper> _notificationHandlers = new();

    public RequestHandlerWrapper GetRequestHandler(Type requestType) =>
        _requestHandlers.GetOrAdd(requestType, static type => CreateRequestHandler(type));

    public NotificationHandlerWrapper GetNotificationHandler(Type notificationType) =>
        _notificationHandlers.GetOrAdd(notificationType, static type =>
            (NotificationHandlerWrapper)Activator.CreateInstance(
                typeof(NotificationHandlerWrapperImpl<>).MakeGenericType(type))!);

    private static RequestHandlerWrapper CreateRequestHandler(Type requestType)
    {
        var requestInterface = Array.Find(
            requestType.GetInterfaces(),
            static type => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IRequest<>))
            ?? throw new ArgumentException($"'{requestType.Name}' does not implement IRequest<TResponse>.", nameof(requestType));
        var wrapperType = typeof(RequestHandlerWrapperImpl<,>)
            .MakeGenericType(requestType, requestInterface.GenericTypeArguments[0]);
        return (RequestHandlerWrapper)Activator.CreateInstance(wrapperType)!;
    }
}

internal abstract class RequestHandlerWrapper
{
    public abstract Task<Result> HandleUntypedAsync(object request, IServiceProvider serviceProvider, CancellationToken cancellationToken);
}

internal abstract class RequestHandlerWrapper<TResponse> : RequestHandlerWrapper
    where TResponse : Result
{
    public abstract Task<TResponse> HandleAsync(IRequest<TResponse> request, IServiceProvider serviceProvider, CancellationToken cancellationToken);
}

internal sealed class RequestHandlerWrapperImpl<TRequest, TResponse> : RequestHandlerWrapper<TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : Result
{
    public override async Task<Result> HandleUntypedAsync(
        object request,
        IServiceProvider serviceProvider,
        CancellationToken cancellationToken) =>
        await HandleAsync((TRequest)request, serviceProvider, cancellationToken).ConfigureAwait(false);

    public override Task<TResponse> HandleAsync(
        IRequest<TResponse> request,
        IServiceProvider serviceProvider,
        CancellationToken cancellationToken)
    {
        var typedRequest = (TRequest)request;

        // The handler is resolved lazily so a short-circuiting behavior never constructs it or its dependencies.
        RequestHandlerContinuation<TResponse> pipeline = token => ResolveHandler(serviceProvider).HandleAsync(typedRequest, token);

        var services = serviceProvider.GetServices<IPipelineBehavior<TRequest, TResponse>>();
        var behaviors = services as IPipelineBehavior<TRequest, TResponse>[] ?? [.. services];
        for (var i = behaviors.Length - 1; i >= 0; i--)
        {
            pipeline = Chain(behaviors[i], typedRequest, pipeline);
        }

        return pipeline(cancellationToken);
    }

    private static RequestHandlerContinuation<TResponse> Chain(
        IPipelineBehavior<TRequest, TResponse> behavior,
        TRequest request,
        RequestHandlerContinuation<TResponse> continuation) =>
        token => behavior.HandleAsync(request, continuation, token);

    private static IRequestHandler<TRequest, TResponse> ResolveHandler(IServiceProvider serviceProvider) =>
        serviceProvider.GetService<IRequestHandler<TRequest, TResponse>>()
        ?? throw new InvalidOperationException($"No handler is registered for request '{typeof(TRequest).Name}'.");
}

internal abstract class NotificationHandlerWrapper
{
    public abstract Task HandleAsync(
        INotification notification,
        IServiceProvider serviceProvider,
        INotificationPublisher publisher,
        CancellationToken cancellationToken);
}

internal sealed class NotificationHandlerWrapperImpl<TNotification> : NotificationHandlerWrapper
    where TNotification : INotification
{
    public override Task HandleAsync(
        INotification notification,
        IServiceProvider serviceProvider,
        INotificationPublisher publisher,
        CancellationToken cancellationToken)
    {
        var services = serviceProvider.GetServices<INotificationHandler<TNotification>>();
        var handlers = services as INotificationHandler<TNotification>[] ?? [.. services];
        if (handlers.Length == 0)
        {
            return Task.CompletedTask;
        }

        var executors = new NotificationHandlerExecutor[handlers.Length];
        for (var i = 0; i < handlers.Length; i++)
        {
            var handler = handlers[i];
            executors[i] = new NotificationHandlerExecutor(
                handler,
                (message, token) => handler.HandleAsync((TNotification)message, token));
        }

        return publisher.PublishAsync(executors, notification, cancellationToken);
    }
}

/// <summary>Creates failed responses for any <see cref="Result"/> or <see cref="Result{TValue}"/> without per-call reflection.</summary>
internal static class ResultFailureFactory<TResponse>
    where TResponse : Result
{
    private static readonly Func<Error, TResponse> Create = Build();

    public static TResponse Failure(Error error) => Create(error);

    private static Func<Error, TResponse> Build()
    {
        if (typeof(TResponse) == typeof(Result))
        {
            return static error => (TResponse)Result.Failure(error);
        }

        // Result's constructor is not accessible, so the only other subtype is Result<TValue>.
        var valueType = typeof(TResponse).GetGenericArguments()[0];
        return typeof(Result)
            .GetMethod(nameof(Result.Failure), 1, [typeof(Error)])!
            .MakeGenericMethod(valueType)
            .CreateDelegate<Func<Error, TResponse>>();
    }
}
