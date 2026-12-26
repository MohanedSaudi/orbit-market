using FluentValidation;

using Orbit.Modules.Ads.Domain.Campaigns;

namespace Orbit.Modules.Ads.Application.Campaigns.CreateCampaign;

internal sealed class CreateCampaignCommandValidator : AbstractValidator<CreateCampaignCommand>
{
    public CreateCampaignCommandValidator()
    {
        RuleFor(x => x.StoreId).NotEmpty();
        RuleFor(x => x.Name)
            .NotEmpty()
            .MaximumLength(Campaign.MaxNameLength);
        RuleFor(x => x.MaxCpcMinorUnits).GreaterThan(0);
        RuleFor(x => x.DailyBudgetLimitMinorUnits)
            .GreaterThan(0)
            .GreaterThanOrEqualTo(x => x.MaxCpcMinorUnits)
            .WithMessage("DailyBudgetLimitMinorUnits must be greater than or equal to MaxCpcMinorUnits.");
        RuleFor(x => x.CurrencyCode)
            .NotEmpty()
            .Length(3);
        RuleFor(x => x.TargetProductId)
            .NotEqual(Guid.Empty)
            .When(x => x.TargetProductId.HasValue);
        RuleFor(x => x)
            .Must(x => x.ScheduleStartsAt.HasValue == x.ScheduleEndsAt.HasValue)
            .WithMessage("ScheduleStartsAt and ScheduleEndsAt must both be provided or both omitted.");
        RuleFor(x => x.ScheduleEndsAt)
            .GreaterThan(x => x.ScheduleStartsAt)
            .When(x => x.ScheduleStartsAt.HasValue && x.ScheduleEndsAt.HasValue)
            .WithMessage("ScheduleEndsAt must be strictly after ScheduleStartsAt.");
    }
}
