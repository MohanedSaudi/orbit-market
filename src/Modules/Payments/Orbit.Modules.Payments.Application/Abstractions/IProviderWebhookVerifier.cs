using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Application.Abstractions;

internal enum ProviderWebhookEventType
{
    Authorized = 0,
    Captured = 1,
    Failed = 2,
    Voided = 3,
    Refunded = 4,
    ChargebackOpened = 5,
}

internal sealed record VerifiedProviderWebhook(
    string ProviderEventId,
    ProviderWebhookEventType EventType,
    Guid PaymentIntentId,
    string ProviderName,
    string ProviderTransactionId,
    long AmountMinorUnits,
    string CurrencyCode,
    DateTimeOffset OccurredAtUtc,
    string? FailureReason,
    Guid? SubOrderId = null,
    Guid? VendorId = null,
    string? ReasonCode = null,
    DateTimeOffset? EvidenceDueAtUtc = null);

internal interface IProviderWebhookVerifier
{
    string SignatureHeaderName { get; }

    string TimestampHeaderName { get; }

    Result<VerifiedProviderWebhook> Verify(
        string rawBody,
        string? signatureHeader,
        string? timestampHeader);
}
