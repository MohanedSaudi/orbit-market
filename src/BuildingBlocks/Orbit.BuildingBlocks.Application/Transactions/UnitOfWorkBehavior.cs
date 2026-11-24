using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.BuildingBlocks.Application.Transactions;

/// <summary>Transaction hook implemented per module by infrastructure (EF Core DbContext plus outbox).</summary>
public interface IUnitOfWork
{
    Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken);
}

/// <summary>Disposing without <see cref="CommitAsync"/> rolls the transaction back.</summary>
public interface IUnitOfWorkTransaction : IAsyncDisposable
{
    /// <summary>Saves changes, writes outbox messages and commits atomically.</summary>
    Task CommitAsync(CancellationToken cancellationToken);
}

/// <summary>Wraps the command handler in a transaction and commits only successful results.</summary>
internal sealed class UnitOfWorkBehavior<TRequest, TResponse>(IUnitOfWork unitOfWork) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>, IBaseCommand
    where TResponse : Result
{
    public async Task<TResponse> HandleAsync(
        TRequest request,
        RequestHandlerContinuation<TResponse> continuation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(continuation);
        var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            var response = await continuation(cancellationToken).ConfigureAwait(false);
            if (response.IsSuccess)
            {
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            return response;
        }
    }
}
