namespace Orbit.Modules.Payments.Domain.Ledger;

internal interface ILedgerAccountRepository
{
    Task<LedgerAccount?> GetByIdAsync(LedgerAccountId id, CancellationToken cancellationToken);

    Task<LedgerAccount?> GetByCodeAsync(string code, CancellationToken cancellationToken);

    Task AddAsync(LedgerAccount account, CancellationToken cancellationToken);
}
