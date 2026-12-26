using FluentValidation;

namespace Orbit.Modules.Ads.Application.Campaigns.GetStoreCampaigns;

internal sealed class GetStoreCampaignsQueryValidator : AbstractValidator<GetStoreCampaignsQuery>
{
    public GetStoreCampaignsQueryValidator()
    {
        RuleFor(x => x.StoreId).NotEmpty();
    }
}
