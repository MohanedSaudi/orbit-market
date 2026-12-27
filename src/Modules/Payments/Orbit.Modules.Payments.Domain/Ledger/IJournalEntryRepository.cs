namespace Orbit.Modules.Payments.Domain.Ledger;

internal interface IJournalEntryRepository
{
    Task<JournalEntry?> GetByIdAsync(JournalEntryId id, CancellationToken cancellationToken);

    Task<JournalEntry?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken);

    Task<IReadOnlyList<JournalEntry>> GetByIdempotencyKeyPrefixAsync(string prefix, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<JournalEntry>>([]);

    Task<bool> ExistsReversalForAsync(JournalEntryId originalEntryId, CancellationToken cancellationToken);

    Task AddAsync(JournalEntry entry, CancellationToken cancellationToken);
}
