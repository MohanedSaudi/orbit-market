using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.BuildingBlocks.Application.Authorization;

/// <summary>Resource-based authorization hook for one request type (for example store membership).</summary>
public interface IRequestAuthorizer<in TRequest>
{
    Task<Result> AuthorizeAsync(TRequest request, CancellationToken cancellationToken);
}

/// <summary>Runs every registered authorizer; the first failure short-circuits the pipeline.</summary>
internal sealed class AuthorizationBehavior<TRequest, TResponse>(
    IEnumerable<IRequestAuthorizer<TRequest>> authorizers) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : Result
{
    public Task<TResponse> HandleAsync(
        TRequest request,
        RequestHandlerContinuation<TResponse> continuation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(continuation);
        var registered = authorizers as IRequestAuthorizer<TRequest>[] ?? [.. authorizers];
        return registered.Length == 0
            ? continuation(cancellationToken)
            : AuthorizeAsync(request, registered, continuation, cancellationToken);
    }

    private static async Task<TResponse> AuthorizeAsync(
        TRequest request,
        IRequestAuthorizer<TRequest>[] registered,
        RequestHandlerContinuation<TResponse> continuation,
        CancellationToken cancellationToken)
    {
        foreach (var authorizer in registered)
        {
            var result = await authorizer.AuthorizeAsync(request, cancellationToken).ConfigureAwait(false);
            if (result.IsFailure)
            {
                return ResultFailureFactory<TResponse>.Failure(result.Error);
            }
        }

        return await continuation(cancellationToken).ConfigureAwait(false);
    }
}
