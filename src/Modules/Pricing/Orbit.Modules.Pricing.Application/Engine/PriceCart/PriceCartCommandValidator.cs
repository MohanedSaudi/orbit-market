using FluentValidation;

namespace Orbit.Modules.Pricing.Application.Engine.PriceCart;

internal sealed class PriceCartCommandValidator : AbstractValidator<PriceCartCommand>
{
    public PriceCartCommandValidator()
    {
        RuleFor(x => x.Lines).NotEmpty();
        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.SkuId).NotEmpty();
            line.RuleFor(l => l.Quantity).GreaterThan(0);
        });
    }
}
