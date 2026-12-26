using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Ads.Contracts.Dtos;

namespace Orbit.Modules.Ads.Application.Wallet.GetAdWalletOverview;

internal sealed record GetAdWalletOverviewQuery(
    Guid StoreId,
    int EntryLimit = 25) : IQuery<AdWalletOverviewDto>;
