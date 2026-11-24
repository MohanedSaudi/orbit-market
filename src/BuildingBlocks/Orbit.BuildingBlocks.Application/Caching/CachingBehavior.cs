using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.BuildingBlocks.Application.Caching;

/// <summary>Opt-in marker for queries whose successful results may be cached.</summary>
public interface ICacheableQuery : IBaseQuery
{
    string CacheKey { get; }

    TimeSpan? Expiration { get; }
}

/// <summary>Cache hook implemented by infrastructure (for example Redis).</summary>
public interface IQueryCache
{
    Task<TResponse?> GetAsync<TResponse>(string key, CancellationToken cancellationToken)
        where TResponse : Result;

    Task SetAsync<TResponse>(string key, TResponse response, TimeSpan? expiration, CancellationToken cancellationToken)
        where TResponse : Result;
}

/// <summary>Serves cache hits and stores successful results only; failures are never cached.</summary>
internal sealed class CachingBehavior<TRequest, TResponse>(IQueryCache cache) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>, ICacheableQuery
    where TResponse : Result
{
    public async Task<TResponse> HandleAsync(
        TRequest request,
        RequestHandlerContinuation<TResponse> continuation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(continuation);
        var cached = await cache.GetAsync<TResponse>(request.CacheKey, cancellationToken).ConfigureAwait(false);
        if (cached is not null)
        {
            return cached;
        }

        var response = await continuation(cancellationToken).ConfigureAwait(false);
        if (response.IsSuccess)
        {
            await cache.SetAsync(request.CacheKey, response, request.Expiration, cancellationToken).ConfigureAwait(false);
        }

        return response;
    }
}
