namespace Orbit.Modules.Payments.Application.Abstractions;

internal enum WebhookInboxAcquireOutcome
{
    Acquired = 0,
    Duplicate = 1,
}

internal interface IProviderWebhookInbox
{
    Task<WebhookInboxAcquireOutcome> TryAcquireAsync(
        VerifiedProviderWebhook webhook,
        string rawPayload,
        CancellationToken cancellationToken);
}
