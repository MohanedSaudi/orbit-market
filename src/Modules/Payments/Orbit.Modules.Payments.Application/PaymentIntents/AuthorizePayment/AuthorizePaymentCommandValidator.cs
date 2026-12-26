using FluentValidation;

using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Application.PaymentIntents.AuthorizePayment;

internal sealed class AuthorizePaymentCommandValidator : AbstractValidator<AuthorizePaymentCommand>
{
    public AuthorizePaymentCommandValidator()
    {
        RuleFor(x => x.OrderGroupId).NotEmpty();
        RuleFor(x => x.BuyerId).NotEmpty();
        RuleFor(x => x.AmountMinorUnits).GreaterThan(0);
        RuleFor(x => x.CurrencyCode).NotEmpty().MaximumLength(3);
        RuleFor(x => x.PaymentMethod).NotEmpty().MaximumLength(32);
        RuleFor(x => x.IdempotencyKey).NotEmpty().MaximumLength(PaymentIntent.MaxIdempotencyKeyLength);
        RuleFor(x => x.Purpose).MaximumLength(32);
        When(
            x => string.Equals(x.Purpose?.Trim(), nameof(PaymentPurpose.AdTopUp), StringComparison.OrdinalIgnoreCase),
            () => RuleFor(x => x.StoreId).NotNull().NotEqual(Guid.Empty));
    }
}
