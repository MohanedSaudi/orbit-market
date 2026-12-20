using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ads.Application.Abstractions;

internal interface IAdsUnitOfWork : IUnitOfWork
{
    Task<Result> FlushChangesAsync(CancellationToken cancellationToken);
}
