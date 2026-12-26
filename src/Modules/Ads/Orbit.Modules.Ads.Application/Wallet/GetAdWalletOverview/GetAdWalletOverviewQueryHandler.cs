using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Contracts.Dtos;
using Orbit.Modules.Ads.Domain.Wallet;

namespace Orbit.Modules.Ads.Application.Wallet.GetAdWalletOverview;

internal sealed class GetAdWalletOverviewQueryHandler(IAdsReadStore readStore)
    : IQueryHandler<GetAdWalletOverviewQuery, AdWalletOverviewDto>
{
    public async Task<Result<AdWalletOverviewDto>> HandleAsync(
        GetAdWalletOverviewQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        AdWalletDto? wallet = await readStore
            .GetWalletByStoreIdAsync(request.StoreId, cancellationToken)
            .ConfigureAwait(false);

        if (wallet is null)
        {
            return WalletErrors.NotFound;
        }

        IReadOnlyList<WalletEntryDto> entries = await readStore
            .GetRecentWalletEntriesAsync(wallet.WalletId, request.EntryLimit, cancellationToken)
            .ConfigureAwait(false);

        return Result.Success(new AdWalletOverviewDto(wallet, entries));
    }
}
