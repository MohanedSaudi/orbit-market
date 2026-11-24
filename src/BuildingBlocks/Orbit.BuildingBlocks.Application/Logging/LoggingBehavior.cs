using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.BuildingBlocks.Application.Logging;

internal static partial class DispatcherLog
{
    [LoggerMessage(EventId = 1001, EventName = "CommandHandling", Level = LogLevel.Debug,
        Message = "Handling command {CommandName}")]
    public static partial void CommandHandling(ILogger logger, string commandName);

    [LoggerMessage(EventId = 1002, EventName = "CommandHandled", Level = LogLevel.Information,
        Message = "Handled command {CommandName} in {ElapsedMilliseconds} ms")]
    public static partial void CommandHandled(ILogger logger, string commandName, double elapsedMilliseconds);

    [LoggerMessage(EventId = 1003, EventName = "CommandFailed", Level = LogLevel.Warning,
        Message = "Command {CommandName} failed with {ErrorCode} ({ErrorType}) in {ElapsedMilliseconds} ms")]
    public static partial void CommandFailed(
        ILogger logger, string commandName, string errorCode, ErrorType errorType, double elapsedMilliseconds);

    [LoggerMessage(EventId = 1004, EventName = "RequestFaulted", Level = LogLevel.Error,
        Message = "Request {RequestName} faulted")]
    public static partial void RequestFaulted(ILogger logger, Exception exception, string requestName);
}

/// <summary>Structured command logging. Request payloads are never logged (PII).</summary>
internal sealed class LoggingBehavior<TRequest, TResponse>(
    ILogger<IDispatcher> logger,
    TimeProvider timeProvider) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>, IBaseCommand
    where TResponse : Result
{
    private static readonly string CommandName = typeof(TRequest).Name;

    public async Task<TResponse> HandleAsync(
        TRequest request,
        RequestHandlerContinuation<TResponse> continuation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(continuation);
        DispatcherLog.CommandHandling(logger, CommandName);
        var started = timeProvider.GetTimestamp();

        var response = await continuation(cancellationToken).ConfigureAwait(false);

        var elapsedMilliseconds = timeProvider.GetElapsedTime(started).TotalMilliseconds;
        if (response.IsSuccess)
        {
            DispatcherLog.CommandHandled(logger, CommandName, elapsedMilliseconds);
        }
        else
        {
            DispatcherLog.CommandFailed(logger, CommandName, response.Error.Code, response.Error.Type, elapsedMilliseconds);
        }

        return response;
    }
}
