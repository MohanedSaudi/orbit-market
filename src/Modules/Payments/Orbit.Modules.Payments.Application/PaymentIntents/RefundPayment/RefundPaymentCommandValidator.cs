using FluentValidation;

using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Application.PaymentIntents.RefundPayment;

internal sealed class RefundPaymentCommandValidator : AbstractValidator<RefundPaymentCommand>
{
    public RefundPaymentCommandValidator()
    {
        RuleFor(x => x.PaymentIntentId).NotEmpty();
        RuleFor(x => x.AmountMinorUnits).GreaterThan(0);
        RuleFor(x => x.CurrencyCode).NotEmpty().MaximumLength(3);
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(PaymentIntent.MaxReasonLength);
        RuleFor(x => x.IdempotencyKey).NotEmpty().MaximumLength(PaymentIntent.MaxIdempotencyKeyLength);
    }
}
