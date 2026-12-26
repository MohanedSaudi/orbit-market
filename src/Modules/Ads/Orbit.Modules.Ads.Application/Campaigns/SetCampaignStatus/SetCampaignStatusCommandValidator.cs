using FluentValidation;

using Orbit.Modules.Ads.Domain.Campaigns;

namespace Orbit.Modules.Ads.Application.Campaigns.SetCampaignStatus;

internal sealed class SetCampaignStatusCommandValidator : AbstractValidator<SetCampaignStatusCommand>
{
    public SetCampaignStatusCommandValidator()
    {
        RuleFor(x => x.StoreId).NotEmpty();
        RuleFor(x => x.CampaignId).NotEmpty();
        RuleFor(x => x.Status)
            .NotEmpty()
            .Must(static s =>
                string.Equals(s.Trim(), nameof(CampaignStatus.Active), StringComparison.OrdinalIgnoreCase)
                || string.Equals(s.Trim(), nameof(CampaignStatus.Paused), StringComparison.OrdinalIgnoreCase))
            .WithMessage("Status must be 'Active' or 'Paused'.");
        RuleFor(x => x.Reason)
            .MaximumLength(Campaign.MaxPauseReasonLength)
            .When(x => x.Reason is not null);
    }
}
