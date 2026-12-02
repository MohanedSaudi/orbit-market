namespace Orbit.Modules.Payments.Domain.Ledger;

internal interface IJournalEntryRepository
{
    Task<JournalEntry?> GetByIdAsync(JournalEntryId id, CancellationToken cancellationToken);

    Task<JournalEntry?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken);

    Task<bool> ExistsReversalForAsync(JournalEntryId originalEntryId, CancellationToken cancellationToken);

    Task AddAsync(JournalEntry entry, CancellationToken cancellationToken);
}
