using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Contracts.Dtos;

namespace Orbit.Modules.Ads.Application.Campaigns.GetStoreCampaigns;

internal sealed class GetStoreCampaignsQueryHandler(IAdsReadStore readStore)
    : IQueryHandler<GetStoreCampaignsQuery, IReadOnlyList<CampaignPerformanceDto>>
{
    public async Task<Result<IReadOnlyList<CampaignPerformanceDto>>> HandleAsync(
        GetStoreCampaignsQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        IReadOnlyList<CampaignPerformanceDto> campaigns = await readStore
            .GetStoreCampaignsAsync(request.StoreId, cancellationToken)
            .ConfigureAwait(false);

        return Result.Success(campaigns);
    }
}
