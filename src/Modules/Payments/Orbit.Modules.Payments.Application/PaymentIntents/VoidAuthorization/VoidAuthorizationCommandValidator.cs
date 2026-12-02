using FluentValidation;

using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Application.PaymentIntents.VoidAuthorization;

internal sealed class VoidAuthorizationCommandValidator : AbstractValidator<VoidAuthorizationCommand>
{
    public VoidAuthorizationCommandValidator()
    {
        RuleFor(x => x.PaymentIntentId).NotEmpty();
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(PaymentIntent.MaxReasonLength);
        RuleFor(x => x.IdempotencyKey).NotEmpty().MaximumLength(PaymentIntent.MaxIdempotencyKeyLength);
    }
}
