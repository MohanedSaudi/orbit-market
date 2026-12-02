using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Infrastructure.Persistence;

namespace Orbit.Modules.Payments.Infrastructure.Ledger;

internal sealed class JournalEntryRepository(PaymentsDbContext dbContext) : IJournalEntryRepository
{
    public Task<JournalEntry?> GetByIdAsync(JournalEntryId id, CancellationToken cancellationToken) =>
        dbContext.JournalEntries
            .Include(x => x.Lines)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<JournalEntry?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken) =>
        dbContext.JournalEntries
            .Include(x => x.Lines)
            .FirstOrDefaultAsync(x => x.IdempotencyKey == idempotencyKey, cancellationToken);

    public Task<bool> ExistsReversalForAsync(JournalEntryId originalEntryId, CancellationToken cancellationToken) =>
        dbContext.JournalEntries
            .AnyAsync(x => x.ReversedEntryId == originalEntryId, cancellationToken);

    public async Task AddAsync(JournalEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        await dbContext.JournalEntries.AddAsync(entry, cancellationToken).ConfigureAwait(false);
    }
}
