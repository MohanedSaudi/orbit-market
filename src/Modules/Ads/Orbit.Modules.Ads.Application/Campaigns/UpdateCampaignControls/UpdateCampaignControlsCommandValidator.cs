using FluentValidation;

namespace Orbit.Modules.Ads.Application.Campaigns.UpdateCampaignControls;

internal sealed class UpdateCampaignControlsCommandValidator : AbstractValidator<UpdateCampaignControlsCommand>
{
    public UpdateCampaignControlsCommandValidator()
    {
        RuleFor(x => x.StoreId).NotEmpty();
        RuleFor(x => x.CampaignId).NotEmpty();
        RuleFor(x => x.MaxCpcMinorUnits).GreaterThan(0);
        RuleFor(x => x.DailyBudgetLimitMinorUnits)
            .GreaterThan(0)
            .GreaterThanOrEqualTo(x => x.MaxCpcMinorUnits)
            .WithMessage("DailyBudgetLimitMinorUnits must be greater than or equal to MaxCpcMinorUnits.");
    }
}
