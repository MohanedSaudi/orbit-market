using FluentValidation;

using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Pricing.Application.Promotions.ReservePromotionBudgets;

internal sealed class ReservePromotionBudgetsCommandValidator : AbstractValidator<ReservePromotionBudgetsCommand>
{
    public ReservePromotionBudgetsCommandValidator()
    {
        RuleFor(x => x.OrderGroupId).NotEmpty();
        RuleFor(x => x.BuyerId).NotEmpty();
        RuleFor(x => x.Lines).NotEmpty();
        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.PromotionId).NotEmpty();
            line.RuleFor(l => l.AmountMinorUnits).GreaterThan(0);
            line.RuleFor(l => l.CurrencyCode)
                .NotEmpty()
                .Must(static code => !string.IsNullOrWhiteSpace(code) && Currency.FromCode(code).IsSuccess)
                .WithMessage("CurrencyCode must be a valid ISO-4217 currency.");
        });
    }
}
