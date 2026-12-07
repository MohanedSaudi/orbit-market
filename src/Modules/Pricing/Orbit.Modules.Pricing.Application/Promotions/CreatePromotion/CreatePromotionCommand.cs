using FluentValidation;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Domain.Promotions;

namespace Orbit.Modules.Pricing.Application.Promotions.CreatePromotion;

internal sealed record CreatePromotionCommand(
    Guid StoreId,
    Guid ActorUserId,
    bool IsAdmin,
    string Name,
    string Stage,
    string StackingGroup,
    int Priority,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    long? TotalBudgetMinorUnits,
    string BudgetCurrencyCode,
    bool AllowsCouponStacking,
    PromotionRuleDto Rule) : ICommand<PromotionDto>;

internal sealed class CreatePromotionCommandValidator : AbstractValidator<CreatePromotionCommand>
{
    public CreatePromotionCommandValidator()
    {
        RuleFor(x => x.StoreId).NotEmpty();
        RuleFor(x => x.ActorUserId).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().MaximumLength(Promotion.MaxNameLength);
        RuleFor(x => x.Stage).NotEmpty();
        RuleFor(x => x.StackingGroup).NotEmpty();
        RuleFor(x => x.EndsAt).GreaterThan(x => x.StartsAt);
        RuleFor(x => x.BudgetCurrencyCode).NotEmpty().Length(3);
        RuleFor(x => x.Rule).NotNull();
    }
}
