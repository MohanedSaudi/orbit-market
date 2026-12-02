using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Infrastructure.Persistence;

namespace Orbit.Modules.Payments.Infrastructure.Ledger;

internal sealed class LedgerAccountRepository(PaymentsDbContext dbContext) : ILedgerAccountRepository
{
    public Task<LedgerAccount?> GetByIdAsync(LedgerAccountId id, CancellationToken cancellationToken) =>
        dbContext.LedgerAccounts.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<LedgerAccount?> GetByCodeAsync(string code, CancellationToken cancellationToken)
    {
        string normalized = code.Trim().ToUpperInvariant();
        return dbContext.LedgerAccounts.FirstOrDefaultAsync(x => x.Code == normalized, cancellationToken);
    }

    public async Task AddAsync(LedgerAccount account, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);
        await dbContext.LedgerAccounts.AddAsync(account, cancellationToken).ConfigureAwait(false);
    }
}
