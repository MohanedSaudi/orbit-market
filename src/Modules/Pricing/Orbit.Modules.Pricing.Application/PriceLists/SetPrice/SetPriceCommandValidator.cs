using FluentValidation;

namespace Orbit.Modules.Pricing.Application.PriceLists.SetPrice;

internal sealed class SetPriceCommandValidator : AbstractValidator<SetPriceCommand>
{
    public SetPriceCommandValidator()
    {
        RuleFor(x => x.SkuId).NotEmpty();
        RuleFor(x => x.ActorUserId).NotEmpty();
        RuleFor(x => x.UnitPriceMinorUnits).GreaterThan(0);
        RuleFor(x => x.CurrencyCode)
            .NotEmpty()
            .Must(static code => string.Equals(code.Trim(), "EGP", StringComparison.OrdinalIgnoreCase))
            .WithMessage("Release 1 pricing supports EGP only.");
        RuleFor(x => x.EffectiveTo)
            .GreaterThan(x => x.EffectiveFrom)
            .When(x => x.EffectiveFrom.HasValue && x.EffectiveTo.HasValue);
        RuleFor(x => x)
            .Must(static x => x.EffectiveFrom.HasValue == x.EffectiveTo.HasValue)
            .WithMessage("EffectiveFrom and EffectiveTo must either both be provided or both be omitted.");
    }
}
