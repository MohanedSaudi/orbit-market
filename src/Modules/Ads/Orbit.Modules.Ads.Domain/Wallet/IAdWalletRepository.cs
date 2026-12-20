namespace Orbit.Modules.Ads.Domain.Wallet;

internal interface IAdWalletRepository
{
    Task<AdWallet?> GetByIdAsync(AdWalletId id, CancellationToken cancellationToken);

    Task<AdWallet?> GetByStoreIdAsync(Guid storeId, CancellationToken cancellationToken);

    Task AddAsync(AdWallet wallet, CancellationToken cancellationToken);
}
