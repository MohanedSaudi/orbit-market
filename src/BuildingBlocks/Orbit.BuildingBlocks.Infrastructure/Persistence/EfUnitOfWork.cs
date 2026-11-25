using Microsoft.EntityFrameworkCore.Storage;

using Orbit.BuildingBlocks.Application.Transactions;

namespace Orbit.BuildingBlocks.Infrastructure.Persistence;

/// <summary>EF Core <see cref="IUnitOfWork"/> backed by a module's <see cref="ModuleDbContextBase"/>.</summary>
public sealed class EfUnitOfWork<TDbContext>(TDbContext dbContext) : IUnitOfWork
    where TDbContext : ModuleDbContextBase
{
    private readonly TDbContext _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));

    public async Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken)
    {
        var dbTransaction = await _dbContext.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        return new EfUnitOfWorkTransaction(_dbContext, dbTransaction);
    }

    private sealed class EfUnitOfWorkTransaction(
        TDbContext dbContext,
        IDbContextTransaction dbTransaction) : IUnitOfWorkTransaction
    {
        private bool _committed;

        public async Task CommitAsync(CancellationToken cancellationToken)
        {
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await dbTransaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            _committed = true;
        }

        public async ValueTask DisposeAsync()
        {
            if (!_committed)
            {
                await dbTransaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            }

            await dbTransaction.DisposeAsync().ConfigureAwait(false);
        }
    }
}
