namespace Orbit.Modules.Payments.Domain.Payouts;

internal interface IBankAccountRepository
{
    Task<BankAccount?> GetByVendorIdAsync(Guid vendorId, CancellationToken cancellationToken);

    Task AddAsync(BankAccount bankAccount, CancellationToken cancellationToken);
}
