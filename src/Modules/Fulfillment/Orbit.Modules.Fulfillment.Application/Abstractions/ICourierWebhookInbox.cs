namespace Orbit.Modules.Fulfillment.Application.Abstractions;

internal enum CourierWebhookInboxOutcome
{
    Acquired = 1,
    Duplicate = 2,
}

internal interface ICourierWebhookInbox
{
    Task<CourierWebhookInboxOutcome> TryAcquireAsync(
        VerifiedCourierWebhook webhook,
        string rawPayload,
        CancellationToken cancellationToken);
}
