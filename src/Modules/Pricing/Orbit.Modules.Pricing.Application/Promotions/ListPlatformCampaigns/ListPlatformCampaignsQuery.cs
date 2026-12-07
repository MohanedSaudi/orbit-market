using FluentValidation;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Contracts.Dtos;

namespace Orbit.Modules.Pricing.Application.Promotions.ListPlatformCampaigns;

internal sealed record ListPlatformCampaignsQuery(
    bool ActiveOnly = true,
    int Limit = 50) : IQuery<IReadOnlyList<PlatformCampaignDto>>;

internal sealed class ListPlatformCampaignsQueryValidator : AbstractValidator<ListPlatformCampaignsQuery>
{
    public ListPlatformCampaignsQueryValidator()
    {
        RuleFor(x => x.Limit).InclusiveBetween(1, 200);
    }
}

internal sealed class ListPlatformCampaignsQueryHandler(
    IPricingReadStore readStore) : IQueryHandler<ListPlatformCampaignsQuery, IReadOnlyList<PlatformCampaignDto>>
{
    public async Task<Result<IReadOnlyList<PlatformCampaignDto>>> HandleAsync(
        ListPlatformCampaignsQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        IReadOnlyList<PlatformCampaignDto> items = await readStore
            .ListPlatformCampaignsAsync(request.ActiveOnly, request.Limit, cancellationToken)
            .ConfigureAwait(false);

        return Result.Success(items);
    }
}
