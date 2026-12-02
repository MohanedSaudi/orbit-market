using FluentValidation;

namespace Orbit.Modules.Payments.Application.PaymentIntents.ProcessProviderWebhook;

internal sealed class ProcessProviderWebhookCommandValidator : AbstractValidator<ProcessProviderWebhookCommand>
{
    public ProcessProviderWebhookCommandValidator()
    {
        RuleFor(x => x.Webhook).NotNull();
        RuleFor(x => x.RawPayload).NotEmpty();
        When(x => x.Webhook is not null, () =>
        {
            RuleFor(x => x.Webhook.ProviderEventId).NotEmpty().MaximumLength(128);
            RuleFor(x => x.Webhook.PaymentIntentId).NotEmpty();
            RuleFor(x => x.Webhook.ProviderName).NotEmpty().MaximumLength(64);
            RuleFor(x => x.Webhook.ProviderTransactionId).NotEmpty().MaximumLength(128);
            RuleFor(x => x.Webhook.AmountMinorUnits).GreaterThan(0);
            RuleFor(x => x.Webhook.CurrencyCode).NotEmpty().MaximumLength(3);
        });
    }
}
