using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using Npgsql;

using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Domain.Placements;
using Orbit.Modules.Ads.Domain.Wallet;

namespace Orbit.Modules.Ads.Infrastructure.Persistence;

internal sealed class AdsUnitOfWork(AdsDbContext dbContext) : IAdsUnitOfWork
{
    public async Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken)
    {
        IDbContextTransaction dbTransaction = await dbContext.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        return new AdsUnitOfWorkTransaction(dbContext, dbTransaction);
    }

    public async Task<Result> FlushChangesAsync(CancellationToken cancellationToken)
    {
        MarkAppendOnlyWalletEntriesAdded(dbContext);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            return WalletErrors.ConcurrencyConflict;
        }
        catch (DbUpdateException ex) when (IsSlotExclusionViolation(ex))
        {
            return BookingErrors.SlotConflict;
        }
    }

    internal static bool IsSlotExclusionViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException pg
        && string.Equals(pg.SqlState, PostgresErrorCodes.ExclusionViolation, StringComparison.Ordinal);

    private static void MarkAppendOnlyWalletEntriesAdded(AdsDbContext dbContext)
    {
        foreach (var walletEntry in dbContext.ChangeTracker.Entries<AdWallet>())
        {
            foreach (WalletEntry entry in walletEntry.Entity.Entries)
            {
                var tracked = dbContext.Entry(entry);
                if (tracked.State is EntityState.Detached or EntityState.Modified)
                {
                    tracked.State = EntityState.Added;
                }
            }
        }
    }

    private sealed class AdsUnitOfWorkTransaction(
        AdsDbContext dbContext,
        IDbContextTransaction dbTransaction) : IUnitOfWorkTransaction
    {
        private bool _committed;

        public async Task CommitAsync(CancellationToken cancellationToken)
        {
            MarkAppendOnlyWalletEntriesAdded(dbContext);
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
