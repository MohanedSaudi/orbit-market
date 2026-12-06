using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Payments.Domain.Payouts;
using Orbit.Modules.Payments.Infrastructure.Persistence;

namespace Orbit.Modules.Payments.Infrastructure.Payouts;

internal sealed class BankAccountRepository(PaymentsDbContext dbContext) : IBankAccountRepository
{
    public Task<BankAccount?> GetByVendorIdAsync(Guid vendorId, CancellationToken cancellationToken) =>
        dbContext.VendorBankAccounts.SingleOrDefaultAsync(x => x.VendorId == vendorId, cancellationToken);

    public async Task AddAsync(BankAccount bankAccount, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bankAccount);
        await dbContext.VendorBankAccounts.AddAsync(bankAccount, cancellationToken).ConfigureAwait(false);
    }
}
