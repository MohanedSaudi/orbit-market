using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Identity.Application.Abstractions;

namespace Orbit.Modules.Identity.Infrastructure.Persistence;

internal sealed class IdentityUnitOfWork(IdentityDbContext dbContext) : IIdentityUnitOfWork
{
    private readonly EfUnitOfWork<IdentityDbContext> _inner = new(dbContext);

    public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken) =>
        _inner.BeginTransactionAsync(cancellationToken);
}
