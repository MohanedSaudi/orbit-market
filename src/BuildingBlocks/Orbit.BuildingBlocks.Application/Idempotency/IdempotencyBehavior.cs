using System.Diagnostics;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.BuildingBlocks.Application.Idempotency;

/// <summary>A command that carries a client-supplied <c>Idempotency-Key</c>.</summary>
public interface IIdempotentCommand : IBaseCommand
{
    string IdempotencyKey { get; }

    /// <summary>
    /// Logical scope partitioning idempotency keys (defaults to the command CLR type full name).
    /// Override to include actor/tenant scope (for example, <c>ordering:checkout:{buyerId}</c>).
    /// </summary>
    string IdempotencyScope => GetType().FullName ?? GetType().Name;
}

/// <summary>Normalized lookup and payload digest for an idempotent command.</summary>
public sealed record IdempotencyRequest(string Scope, string Key, string RequestHash);

public enum IdempotencyStatus
{
    /// <summary>The key is new (or expired and reclaimed) and is now reserved for this request.</summary>
    Started = 0,

    /// <summary>The key was already completed with the same payload hash; <see cref="IdempotencyEntry{TResponse}.Response"/> is replayed.</summary>
    Completed = 1,

    /// <summary>Another identical request with this key is currently executing; return 409 Conflict with Retry-After.</summary>
    InProgress = 2,

    /// <summary>The key was already used with a different payload hash; return 422 Unprocessable Entity.</summary>
    PayloadMismatch = 3,

    /// <summary>The store rejected the request with a custom <see cref="IdempotencyEntry{TResponse}.Error"/>.</summary>
    Rejected = 4
}

public sealed record IdempotencyEntry<TResponse>(
    IdempotencyStatus Status,
    TResponse? Response = null,
    Error? Error = null,
    Guid ReservationId = default,
    int? RetryAfterSeconds = null)
    where TResponse : Result;

/// <summary>Factory helpers for creating <see cref="IdempotencyEntry{TResponse}"/> instances.</summary>
public static class IdempotencyEntry
{
    public static IdempotencyEntry<TResponse> Started<TResponse>(Guid reservationId)
        where TResponse : Result =>
        new(IdempotencyStatus.Started, ReservationId: reservationId);

    public static IdempotencyEntry<TResponse> Completed<TResponse>(TResponse response)
        where TResponse : Result =>
        new(IdempotencyStatus.Completed, Response: response);

    public static IdempotencyEntry<TResponse> InProgress<TResponse>(int retryAfterSeconds = IdempotencyOptions.DefaultRetryAfterSeconds)
        where TResponse : Result =>
        new(IdempotencyStatus.InProgress, Error: IdempotencyErrors.InProgress, RetryAfterSeconds: Math.Max(1, retryAfterSeconds));

    public static IdempotencyEntry<TResponse> PayloadMismatch<TResponse>()
        where TResponse : Result =>
        new(IdempotencyStatus.PayloadMismatch, Error: IdempotencyErrors.PayloadMismatch);
}

/// <summary>Storage hook (scope + key + SHA-256 payload hash + TTL) implemented by infrastructure.</summary>
public interface IIdempotencyStore
{
    Task<IdempotencyEntry<TResponse>> TryBeginAsync<TResponse>(IdempotencyRequest request, CancellationToken cancellationToken)
        where TResponse : Result;

    Task CompleteAsync<TResponse>(IdempotencyRequest request, Guid reservationId, TResponse response, CancellationToken cancellationToken)
        where TResponse : Result;

    /// <summary>Frees a reserved <c>InProgress</c> key after a fault so the client can safely retry.</summary>
    Task ReleaseAsync(IdempotencyRequest request, Guid reservationId, CancellationToken cancellationToken);
}

internal static partial class IdempotencyLog
{
    [LoggerMessage(EventId = 1101, EventName = "IdempotencyReplayed", Level = LogLevel.Information,
        Message = "Replayed completed idempotent response for command {CommandName} in scope {Scope}")]
    public static partial void Replayed(ILogger logger, string commandName, string scope);

    [LoggerMessage(EventId = 1102, EventName = "IdempotencyInProgress", Level = LogLevel.Warning,
        Message = "Rejected concurrent duplicate command {CommandName} in scope {Scope} while previous request is in progress (Retry-After: {RetryAfterSeconds}s)")]
    public static partial void InProgress(ILogger logger, string commandName, string scope, int retryAfterSeconds);

    [LoggerMessage(EventId = 1103, EventName = "IdempotencyPayloadMismatch", Level = LogLevel.Warning,
        Message = "Rejected command {CommandName} in scope {Scope} due to Idempotency-Key reuse with a different payload hash")]
    public static partial void PayloadMismatch(ILogger logger, string commandName, string scope);

    [LoggerMessage(EventId = 1104, EventName = "IdempotencyReleased", Level = LogLevel.Warning,
        Message = "Released InProgress idempotency reservation for faulted command {CommandName} in scope {Scope}")]
    public static partial void Released(ILogger logger, string commandName, string scope);
}

internal sealed class IdempotencyBehavior<TRequest, TResponse>(
    IServiceProvider serviceProvider,
    ILogger<IDispatcher> logger,
    IIdempotencyStoreResolver? storeResolver = null,
    IIdempotencyRequestHasher? hasher = null,
    IIdempotencyExecutionContext? executionContext = null) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>, IIdempotentCommand
    where TResponse : Result
{
    private static readonly string CommandName = typeof(TRequest).Name;
    private readonly IIdempotencyRequestHasher _hasher = hasher ?? CanonicalJsonIdempotencyRequestHasher.Instance;

    public async Task<TResponse> HandleAsync(
        TRequest request,
        RequestHandlerContinuation<TResponse> continuation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(continuation);

        if (string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            RecordOutcome("missing_key");
            return ResultFailureFactory<TResponse>.Failure(IdempotencyErrors.MissingKey);
        }

        string trimmedKey = request.IdempotencyKey.Trim();
        if (trimmedKey.Length > IdempotencyOptions.MaxKeyLength || HasControlCharacters(trimmedKey))
        {
            RecordOutcome("invalid_key");
            return ResultFailureFactory<TResponse>.Failure(IdempotencyErrors.InvalidKey);
        }

        string scope = string.IsNullOrWhiteSpace(request.IdempotencyScope)
            ? typeof(TRequest).FullName ?? CommandName
            : request.IdempotencyScope.Trim();
        if (scope.Length > IdempotencyOptions.MaxScopeLength)
        {
            scope = scope[..IdempotencyOptions.MaxScopeLength];
        }

        string requestHash = _hasher.ComputeHash(request);
        var idempotencyRequest = new IdempotencyRequest(scope, trimmedKey, requestHash);
        IIdempotencyStore store = storeResolver is not null
            ? storeResolver.Resolve(typeof(TRequest), serviceProvider)
            : serviceProvider.GetRequiredService<IIdempotencyStore>();

        IdempotencyEntry<TResponse> entry = await store
            .TryBeginAsync<TResponse>(idempotencyRequest, cancellationToken)
            .ConfigureAwait(false);

        switch (entry.Status)
        {
            case IdempotencyStatus.Completed:
                RecordOutcome("replayed");
                executionContext?.Record(trimmedKey, wasReplayed: true);
                IdempotencyLog.Replayed(logger, CommandName, scope);
                return entry.Response
                    ?? throw new InvalidOperationException("Idempotency store returned a completed entry without a response.");

            case IdempotencyStatus.InProgress:
                int retryAfter = entry.RetryAfterSeconds is > 0
                    ? entry.RetryAfterSeconds.Value
                    : IdempotencyOptions.DefaultRetryAfterSeconds;
                RecordOutcome("in_progress");
                executionContext?.Record(trimmedKey, wasReplayed: false, retryAfterSeconds: retryAfter);
                IdempotencyLog.InProgress(logger, CommandName, scope, retryAfter);
                return ResultFailureFactory<TResponse>.Failure(entry.Error ?? IdempotencyErrors.InProgress);

            case IdempotencyStatus.PayloadMismatch:
                RecordOutcome("payload_mismatch");
                executionContext?.Record(trimmedKey, wasReplayed: false);
                IdempotencyLog.PayloadMismatch(logger, CommandName, scope);
                return ResultFailureFactory<TResponse>.Failure(entry.Error ?? IdempotencyErrors.PayloadMismatch);

            case IdempotencyStatus.Rejected:
                RecordOutcome("rejected");
                executionContext?.Record(trimmedKey, wasReplayed: false, retryAfterSeconds: entry.RetryAfterSeconds);
                return ResultFailureFactory<TResponse>.Failure(entry.Error
                    ?? throw new InvalidOperationException("Idempotency store returned a rejected entry without an error."));
        }

        RecordOutcome("started");
        executionContext?.Record(trimmedKey, wasReplayed: false);

        TResponse response;
        try
        {
            response = await continuation(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            RecordOutcome("released");
            IdempotencyLog.Released(logger, CommandName, scope);
            await store.ReleaseAsync(idempotencyRequest, entry.ReservationId, CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        if (response.IsFailure && response.Error.Type is ErrorType.Conflict or ErrorType.Failure)
        {
            RecordOutcome("released");
            IdempotencyLog.Released(logger, CommandName, scope);
            await store.ReleaseAsync(idempotencyRequest, entry.ReservationId, CancellationToken.None).ConfigureAwait(false);
            return response;
        }

        await store.CompleteAsync(idempotencyRequest, entry.ReservationId, response, cancellationToken).ConfigureAwait(false);
        return response;
    }

    private static void RecordOutcome(string outcome)
    {
        Activity.Current?.SetTag("orbit.idempotency.outcome", outcome);
        IdempotencyTelemetry.Outcomes.Add(
            1,
            new KeyValuePair<string, object?>("orbit.request.name", CommandName),
            new KeyValuePair<string, object?>("orbit.idempotency.outcome", outcome));
    }

    private static bool HasControlCharacters(string value)
    {
        foreach (char c in value)
        {
            if (char.IsControl(c))
            {
                return true;
            }
        }

        return false;
    }
}
