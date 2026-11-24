using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Logging;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.BuildingBlocks.Application.Exceptions;

/// <summary>Translates a fault (for example a concurrency exception) into a typed <see cref="Error"/>.</summary>
public interface IExceptionErrorMapper
{
    /// <returns>The error to return, or <see langword="null"/> when this mapper does not handle the exception.</returns>
    Error? TryMap(Exception exception);
}

public static class ExceptionHandlingErrors
{
    public static readonly Error Unexpected = Error.Failure("General.Unexpected", "An unexpected error occurred.");
}

/// <summary>Logs faults and turns them into failed results (500 unless a mapper says otherwise). Cancellation propagates.</summary>
internal sealed class ExceptionHandlingBehavior<TRequest, TResponse>(
    ILogger<IDispatcher> logger,
    IEnumerable<IExceptionErrorMapper> mappers) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : Result
{
    private static readonly string RequestName = typeof(TRequest).Name;

    public async Task<TResponse> HandleAsync(
        TRequest request,
        RequestHandlerContinuation<TResponse> continuation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(continuation);
        try
        {
            return await continuation(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (!IsCancellation(exception, cancellationToken))
        {
            DispatcherLog.RequestFaulted(logger, exception, RequestName);
            return ResultFailureFactory<TResponse>.Failure(Map(exception));
        }
    }

    private static bool IsCancellation(Exception exception, CancellationToken cancellationToken) =>
        exception is OperationCanceledException && cancellationToken.IsCancellationRequested;

    private Error Map(Exception exception)
    {
        foreach (var mapper in mappers)
        {
            if (mapper.TryMap(exception) is { } error)
            {
                return error;
            }
        }

        return ExceptionHandlingErrors.Unexpected;
    }
}
