using FluentValidation;

using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Reporting.FinanceTrialBalance;

internal sealed class FinanceTrialBalanceValidator : AbstractValidator<FinanceTrialBalanceRequest>
{
    public FinanceTrialBalanceValidator()
    {
        RuleFor(x => x.CurrencyCode)
            .NotEmpty()
            .Must(code => Currency.FromCode(code).IsSuccess)
            .WithMessage("Currency code must be a supported ISO-4217 code.");
    }
}
