using FluentValidation;

using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ads.Application.Wallet.TopUpAdWallet;

internal sealed class TopUpAdWalletCommandValidator : AbstractValidator<TopUpAdWalletCommand>
{
    public TopUpAdWalletCommandValidator()
    {
        RuleFor(x => x.StoreId).NotEmpty();
        RuleFor(x => x.AmountMinorUnits).GreaterThan(0);
        RuleFor(x => x.CurrencyCode)
            .NotEmpty()
            .Must(code => Currency.FromCode(code).IsSuccess)
            .WithMessage("CurrencyCode must be a supported ISO-4217 code.");
        RuleFor(x => x.PaymentMethod).NotEmpty().MaximumLength(64);
        RuleFor(x => x.IdempotencyKey).NotEmpty().MaximumLength(256);
    }
}
