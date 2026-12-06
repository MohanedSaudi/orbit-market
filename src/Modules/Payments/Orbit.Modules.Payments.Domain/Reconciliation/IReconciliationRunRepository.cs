using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Reconciliation;

internal interface IReconciliationRunRepository
{
    Task<ReconciliationRun?> GetByDateAsync(
        DateOnly reportDate,
        string providerName,
        Currency currency,
        CancellationToken cancellationToken);

    Task AddAsync(ReconciliationRun run, CancellationToken cancellationToken);
}
