using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Payments.Application.Abstractions;

namespace Orbit.Modules.Payments.Application.PaymentIntents.ProcessProviderWebhook;

internal sealed record ProcessProviderWebhookCommand(
    VerifiedProviderWebhook Webhook,
    string RawPayload) : ICommand<ProcessProviderWebhookResult>;

internal sealed record ProcessProviderWebhookResult(
    bool WasDuplicate,
    string ProviderEventId,
    Guid PaymentIntentId);
