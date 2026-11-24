using Orbit.BuildingBlocks.Domain;

namespace Orbit.BuildingBlocks.Application.Messaging;

/// <summary>A request dispatched to exactly one handler. Every response is a <see cref="Result"/>.</summary>
public interface IRequest<TResponse>
    where TResponse : Result
{
}

/// <summary>Marker for state-changing requests (command pipeline).</summary>
public interface IBaseCommand
{
}

/// <summary>Marker for read-only requests (query pipeline).</summary>
public interface IBaseQuery
{
}

public interface ICommand : IRequest<Result>, IBaseCommand
{
}

public interface ICommand<TResponse> : IRequest<Result<TResponse>>, IBaseCommand
{
}

public interface IQuery<TResponse> : IRequest<Result<TResponse>>, IBaseQuery
{
}

/// <summary>
/// A query whose items are streamed. Authorization, validation and caching run before the stream is returned;
/// the caller enumerates the stream after the pipeline completes.
/// </summary>
public interface IStreamQuery<TItem> : IQuery<IAsyncEnumerable<TItem>>
{
}

public interface IRequestHandler<in TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : Result
{
    Task<TResponse> HandleAsync(TRequest request, CancellationToken cancellationToken);
}

public interface ICommandHandler<in TCommand> : IRequestHandler<TCommand, Result>
    where TCommand : ICommand
{
}

public interface ICommandHandler<in TCommand, TResponse> : IRequestHandler<TCommand, Result<TResponse>>
    where TCommand : ICommand<TResponse>
{
}

public interface IQueryHandler<in TQuery, TResponse> : IRequestHandler<TQuery, Result<TResponse>>
    where TQuery : IQuery<TResponse>
{
}

public interface IStreamQueryHandler<in TQuery, TItem> : IQueryHandler<TQuery, IAsyncEnumerable<TItem>>
    where TQuery : IStreamQuery<TItem>
{
}

/// <summary>Invokes the next pipeline stage (or the handler).</summary>
public delegate Task<TResponse> RequestHandlerContinuation<TResponse>(CancellationToken cancellationToken);

/// <summary>
/// Cross-cutting stage wrapped around a handler. Behaviors run in registration order (first registered is outermost).
/// Generic constraints decide which requests a behavior applies to.
/// </summary>
public interface IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : Result
{
    Task<TResponse> HandleAsync(TRequest request, RequestHandlerContinuation<TResponse> continuation, CancellationToken cancellationToken);
}

public interface IDispatcher
{
    Task<TResponse> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken)
        where TResponse : Result;

    /// <summary>Dispatches a request whose type is only known at runtime.</summary>
    Task<Result> SendAsync(object request, CancellationToken cancellationToken);

    Task PublishAsync<TNotification>(TNotification notification, CancellationToken cancellationToken)
        where TNotification : INotification;

    /// <summary>Publishes a notification whose type is only known at runtime.</summary>
    Task PublishAsync(object notification, CancellationToken cancellationToken);
}
