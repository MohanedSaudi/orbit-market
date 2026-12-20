using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Ads.Domain.Wallet;
using Orbit.Modules.Ads.Infrastructure.Persistence;

namespace Orbit.Modules.Ads.Infrastructure.Wallet;

internal sealed class AdWalletRepository(AdsDbContext dbContext) : IAdWalletRepository
{
    public Task<AdWallet?> GetByIdAsync(AdWalletId id, CancellationToken cancellationToken) =>
        dbContext.AdWallets.FirstOrDefaultAsync(w => w.Id == id, cancellationToken);

    public Task<AdWallet?> GetByStoreIdAsync(Guid storeId, CancellationToken cancellationToken) =>
        dbContext.AdWallets.FirstOrDefaultAsync(w => w.StoreId == storeId, cancellationToken);

    public async Task AddAsync(AdWallet wallet, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(wallet);
        await dbContext.AdWallets.AddAsync(wallet, cancellationToken).ConfigureAwait(false);
    }
}
