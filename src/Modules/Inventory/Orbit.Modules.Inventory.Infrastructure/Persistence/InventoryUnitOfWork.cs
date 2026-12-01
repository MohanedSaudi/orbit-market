using Microsoft.EntityFrameworkCore.Storage;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Application.Abstractions;

namespace Orbit.Modules.Inventory.Infrastructure.Persistence;

internal sealed class InventoryUnitOfWork(
    InventoryDbContext dbContext,
    IDispatcher dispatcher) : IInventoryUnitOfWork
{
    public async Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken)
    {
        IDbContextTransaction dbTransaction = await dbContext.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        return new InventoryUnitOfWorkTransaction(dbContext, dispatcher, dbTransaction);
    }

    private sealed class InventoryUnitOfWorkTransaction(
        InventoryDbContext dbContext,
        IDispatcher dispatcher,
        IDbContextTransaction dbTransaction) : IUnitOfWorkTransaction
    {
        private bool _committed;

        public async Task CommitAsync(CancellationToken cancellationToken)
        {
            await DispatchDomainEventsAsync(cancellationToken).ConfigureAwait(false);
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

        private async Task DispatchDomainEventsAsync(CancellationToken cancellationToken)
        {
            List<IDomainEvent> pending = [];
            foreach (var entry in dbContext.ChangeTracker.Entries<IHasDomainEvents>())
            {
                if (entry.Entity.DomainEvents.Count == 0)
                {
                    continue;
                }

                pending.AddRange(entry.Entity.DomainEvents);
                entry.Entity.ClearDomainEvents();
            }

            foreach (IDomainEvent domainEvent in pending)
            {
                Type notificationType = typeof(DomainEventNotification<>).MakeGenericType(domainEvent.GetType());
                object notification = Activator.CreateInstance(notificationType, domainEvent)!;
                await dispatcher.PublishAsync(notification, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
