using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.BuildingBlocks.Application.Idempotency;

/// <summary>A command that carries a client-supplied Idempotency-Key.</summary>
public interface IIdempotentCommand : IBaseCommand
{
    string IdempotencyKey { get; }
}

public enum IdempotencyStatus
{
    /// <summary>The key is new and is now reserved for this request.</summary>
    Started = 0,

    /// <summary>The key was already completed; <see cref="IdempotencyEntry{TResponse}.Response"/> is replayed.</summary>
    Completed = 1,

    /// <summary>The store refuses the request (for example in progress or payload mismatch); <see cref="IdempotencyEntry{TResponse}.Error"/> is returned.</summary>
    Rejected = 2
}

public sealed record IdempotencyEntry<TResponse>(
    IdempotencyStatus Status,
    TResponse? Response = null,
    Error? Error = null)
    where TResponse : Result;

/// <summary>Storage hook (key plus payload hash, TTL) implemented by infrastructure.</summary>
public interface IIdempotencyStore
{
    Task<IdempotencyEntry<TResponse>> TryBeginAsync<TResponse>(IIdempotentCommand command, CancellationToken cancellationToken)
        where TResponse : Result;

    Task CompleteAsync<TResponse>(IIdempotentCommand command, TResponse response, CancellationToken cancellationToken)
        where TResponse : Result;

    /// <summary>Frees a reserved key after a fault so the client can retry.</summary>
    Task ReleaseAsync(IIdempotentCommand command, CancellationToken cancellationToken);
}

internal sealed class IdempotencyBehavior<TRequest, TResponse>(IIdempotencyStore store) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>, IIdempotentCommand
    where TResponse : Result
{
    public async Task<TResponse> HandleAsync(
        TRequest request,
        RequestHandlerContinuation<TResponse> continuation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(continuation);
        var entry = await store.TryBeginAsync<TResponse>(request, cancellationToken).ConfigureAwait(false);
        switch (entry.Status)
        {
            case IdempotencyStatus.Completed:
                return entry.Response
                    ?? throw new InvalidOperationException("Idempotency store returned a completed entry without a response.");
            case IdempotencyStatus.Rejected:
                return ResultFailureFactory<TResponse>.Failure(entry.Error
                    ?? throw new InvalidOperationException("Idempotency store returned a rejected entry without an error."));
        }

        TResponse response;
        try
        {
            response = await continuation(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await store.ReleaseAsync(request, CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        await store.CompleteAsync(request, response, cancellationToken).ConfigureAwait(false);
        return response;
    }
}
