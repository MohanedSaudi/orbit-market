using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Fulfillment.Application.Abstractions;

internal enum CourierWebhookStatus
{
    InTransit = 0,
    OutForDelivery = 1,
    Delivered = 2,
    DeliveryFailed = 3,
    ReturnInTransit = 4,
    ReturnReceived = 5,
}

internal sealed record VerifiedCourierWebhook(
    string CarrierCode,
    string ExternalEventId,
    string TrackingNumber,
    CourierWebhookStatus Status,
    string? Location,
    string? Description,
    DateTimeOffset OccurredAtUtc);

internal interface ICourierWebhookVerifier
{
    string GetSignatureHeaderName(string carrierCode);

    string GetTimestampHeaderName(string carrierCode);

    Result<VerifiedCourierWebhook> Verify(
        string carrierCode,
        string rawBody,
        string? signatureHeader,
        string? timestampHeader);
}
