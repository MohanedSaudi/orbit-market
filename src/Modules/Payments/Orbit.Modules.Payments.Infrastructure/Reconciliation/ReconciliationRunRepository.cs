using Microsoft.EntityFrameworkCore;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.Reconciliation;
using Orbit.Modules.Payments.Infrastructure.Persistence;

namespace Orbit.Modules.Payments.Infrastructure.Reconciliation;

internal sealed class ReconciliationRunRepository(PaymentsDbContext dbContext) : IReconciliationRunRepository
{
    public Task<ReconciliationRun?> GetByDateAsync(
        DateOnly reportDate,
        string providerName,
        Currency currency,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(currency);
        string normalizedProvider = providerName.Trim().ToLowerInvariant();

        return dbContext.ReconciliationRuns
            .Include(r => r.Discrepancies)
            .SingleOrDefaultAsync(
                r => r.ReportDate == reportDate
                    && r.ProviderName == normalizedProvider
                    && r.Currency == currency,
                cancellationToken);
    }

    public async Task AddAsync(ReconciliationRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        await dbContext.ReconciliationRuns.AddAsync(run, cancellationToken).ConfigureAwait(false);
    }
}
