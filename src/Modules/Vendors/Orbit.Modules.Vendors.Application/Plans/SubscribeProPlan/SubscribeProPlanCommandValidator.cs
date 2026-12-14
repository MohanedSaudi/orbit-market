using FluentValidation;

namespace Orbit.Modules.Vendors.Application.Plans.SubscribeProPlan;

internal sealed class SubscribeProPlanCommandValidator : AbstractValidator<SubscribeProPlanCommand>
{
    public SubscribeProPlanCommandValidator()
    {
        RuleFor(x => x.StoreId).NotEmpty();
        RuleFor(x => x.ActorUserId).NotEmpty();
    }
}
