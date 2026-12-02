using Microsoft.EntityFrameworkCore.Storage;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Application.Abstractions;

namespace Orbit.Modules.Ordering.Infrastructure.Persistence;

internal sealed class OrderingUnitOfWork(
    OrderingDbContext dbContext,
    IDispatcher dispatcher) : IOrderingUnitOfWork
{
    public async Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken)
    {
        IDbContextTransaction dbTransaction = await dbContext.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        return new OrderingUnitOfWorkTransaction(dbContext, dispatcher, dbTransaction);
    }

    private sealed class OrderingUnitOfWorkTransaction(
        OrderingDbContext dbContext,
        IDispatcher dispatcher,
        IDbContextTransaction dbTransaction) : IUnitOfWorkTransaction
    {
        private bool _committed;

        public async Task CommitAsync(CancellationToken cancellationToken)
        {
            List<IDomainEvent> pending = CollectPendingDomainEvents();
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await DispatchDomainEventsAsync(pending, cancellationToken).ConfigureAwait(false);
            if (dbContext.ChangeTracker.HasChanges())
            {
                await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }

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

        private List<IDomainEvent> CollectPendingDomainEvents()
        {
            List<IDomainEvent> pending = [];
            foreach (var entry in dbContext.ChangeTracker.Entries<IHasDomainEvents>())
            {
                if (entry.Entity.DomainEvents.Count > 0)
                {
                    pending.AddRange(entry.Entity.DomainEvents);
                }
            }

            return pending;
        }

        private async Task DispatchDomainEventsAsync(
            List<IDomainEvent> pending,
            CancellationToken cancellationToken)
        {
            foreach (IDomainEvent domainEvent in pending)
            {
                Type notificationType = typeof(DomainEventNotification<>).MakeGenericType(domainEvent.GetType());
                object notification = Activator.CreateInstance(notificationType, domainEvent)!;
                await dispatcher.PublishAsync(notification, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
