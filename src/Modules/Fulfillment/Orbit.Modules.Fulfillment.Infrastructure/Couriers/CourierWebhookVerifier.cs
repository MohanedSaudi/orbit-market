using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Application.Abstractions;
using Orbit.Modules.Fulfillment.Domain.Shipments;

namespace Orbit.Modules.Fulfillment.Infrastructure.Couriers;

internal sealed class CourierWebhookVerifier(
    IOptions<FulfillmentOptions> options,
    TimeProvider timeProvider,
    ILogger<CourierWebhookVerifier> logger) : ICourierWebhookVerifier
{
    private const string SignaturePrefix = "sha256=";

    public string GetSignatureHeaderName(string carrierCode) =>
        ResolveProvider(carrierCode)?.WebhookSignatureHeader is { Length: > 0 } header
            ? header
            : "X-Courier-Signature";

    public string GetTimestampHeaderName(string carrierCode) =>
        ResolveProvider(carrierCode)?.WebhookTimestampHeader is { Length: > 0 } header
            ? header
            : "X-Courier-Timestamp";

    public Result<VerifiedCourierWebhook> Verify(
        string carrierCode,
        string rawBody,
        string? signatureHeader,
        string? timestampHeader)
    {
        ArgumentNullException.ThrowIfNull(rawBody);

        string normalizedCarrier = string.IsNullOrWhiteSpace(carrierCode)
            ? string.Empty
            : carrierCode.Trim().ToUpperInvariant();

        CourierProviderOptions? provider = ResolveProvider(normalizedCarrier);
        if (provider is null || string.IsNullOrWhiteSpace(provider.WebhookHmacSecret))
        {
            return Reject(normalizedCarrier, "missing_signing_secret", "Fulfillment.WebhookSecretNotConfigured", "Courier webhook verification is not configured.");
        }

        if (string.IsNullOrWhiteSpace(signatureHeader))
        {
            return Reject(normalizedCarrier, "missing_signature_header", "Fulfillment.InvalidWebhookSignature", "Courier webhook signature header is missing.");
        }

        if (string.IsNullOrWhiteSpace(timestampHeader))
        {
            return Reject(normalizedCarrier, "missing_timestamp_header", "Fulfillment.WebhookTimestampExpired", "Courier webhook timestamp header is missing.");
        }

        string trimmedTimestamp = timestampHeader.Trim();
        if (!long.TryParse(trimmedTimestamp, NumberStyles.Integer, CultureInfo.InvariantCulture, out long unixSeconds))
        {
            return Reject(normalizedCarrier, "invalid_timestamp", "Fulfillment.WebhookTimestampExpired", "Courier webhook timestamp header is invalid.");
        }

        DateTimeOffset eventTimestamp;
        try
        {
            eventTimestamp = DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
        }
        catch (ArgumentOutOfRangeException)
        {
            return Reject(normalizedCarrier, "invalid_timestamp_range", "Fulfillment.WebhookTimestampExpired", "Courier webhook timestamp is out of range.");
        }

        if ((timeProvider.GetUtcNow() - eventTimestamp).Duration() > options.Value.WebhookMaxSkew)
        {
            return Reject(normalizedCarrier, "stale_timestamp", "Fulfillment.WebhookTimestampExpired", "Courier webhook timestamp is outside the allowed replay window.");
        }

        string trimmedSignature = signatureHeader.Trim();
        string hexSignature = trimmedSignature.StartsWith(SignaturePrefix, StringComparison.OrdinalIgnoreCase)
            ? trimmedSignature[SignaturePrefix.Length..]
            : trimmedSignature;

        byte[] providedBytes;
        try
        {
            providedBytes = Convert.FromHexString(hexSignature);
        }
        catch (FormatException)
        {
            return Reject(normalizedCarrier, "invalid_signature_hex", "Fulfillment.InvalidWebhookSignature", "Courier webhook signature format is invalid.");
        }

        byte[] keyBytes = Encoding.UTF8.GetBytes(provider.WebhookHmacSecret);
        byte[] signedPayload = Encoding.UTF8.GetBytes($"{trimmedTimestamp}.{rawBody}");
        byte[] expectedBytes = HMACSHA256.HashData(keyBytes, signedPayload);

        if (providedBytes.Length != expectedBytes.Length
            || !CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes))
        {
            return Reject(normalizedCarrier, "signature_mismatch", "Fulfillment.InvalidWebhookSignature", "Courier webhook signature verification failed.");
        }

        Result<VerifiedCourierWebhook> parsed = ParsePayload(normalizedCarrier, rawBody, eventTimestamp);
        if (parsed.IsSuccess)
        {
            FulfillmentCourierTelemetry.WebhookVerifications.Add(
                1,
                new KeyValuePair<string, object?>("carrier", normalizedCarrier),
                new KeyValuePair<string, object?>("outcome", "verified"));
        }

        return parsed;
    }

    private CourierProviderOptions? ResolveProvider(string? carrierCode) =>
        carrierCode?.Trim().ToUpperInvariant() switch
        {
            BostaCourierGateway.Code => options.Value.Bosta,
            AramexCourierGateway.Code => options.Value.Aramex,
            _ => null,
        };

    private Error Reject(string carrierCode, string reason, string errorCode, string description)
    {
        string safeCarrier = string.IsNullOrEmpty(carrierCode) ? "UNKNOWN" : carrierCode;
        FulfillmentCourierTelemetry.WebhookVerifications.Add(
            1,
            new KeyValuePair<string, object?>("carrier", safeCarrier),
            new KeyValuePair<string, object?>("outcome", "unauthorized"),
            new KeyValuePair<string, object?>("reason", reason));
        FulfillmentCourierTelemetry.WebhookRejected(logger, safeCarrier, reason);
        return Error.Unauthorized(errorCode, description);
    }

    private static Result<VerifiedCourierWebhook> ParsePayload(
        string carrierCode,
        string rawBody,
        DateTimeOffset fallbackTimestamp)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(rawBody);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return Error.Validation("Fulfillment.InvalidWebhookPayload", "Courier webhook payload must be a JSON object.");
            }

            string? eventId = TryGetString(root, "eventId") ?? TryGetString(root, "id");
            string? tracking = TryGetString(root, "trackingNumber") ?? TryGetString(root, "waybillNumber");
            if (string.IsNullOrWhiteSpace(eventId) || TrackingNumber.Create(carrierCode, tracking).IsFailure)
            {
                return Error.Validation("Fulfillment.InvalidWebhookPayload", "Courier webhook requires valid eventId and trackingNumber.");
            }

            if (!TryMapStatus(root, out CourierWebhookStatus status))
            {
                return Error.Validation("Fulfillment.InvalidWebhookPayload", "Courier webhook status is missing or unsupported.");
            }

            DateTimeOffset occurredAt = root.TryGetProperty("occurredAt", out JsonElement ts)
                && ts.ValueKind == JsonValueKind.String
                && DateTimeOffset.TryParse(ts.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset parsedTs)
                ? parsedTs.ToUniversalTime()
                : fallbackTimestamp;

            return Result.Success(new VerifiedCourierWebhook(
                carrierCode,
                eventId.Trim(),
                tracking!.Trim(),
                status,
                TryGetString(root, "location"),
                TryGetString(root, "description"),
                occurredAt));
        }
        catch (JsonException)
        {
            return Error.Validation("Fulfillment.InvalidWebhookPayload", "Courier webhook payload is not valid JSON.");
        }
    }

    private static bool TryMapStatus(JsonElement root, out CourierWebhookStatus status)
    {
        if (root.TryGetProperty("state", out JsonElement stateElement) && stateElement.ValueKind == JsonValueKind.Number
            && stateElement.TryGetInt32(out int code))
        {
            status = code switch
            {
                24 or 25 or 30 => CourierWebhookStatus.InTransit,
                40 or 41 => CourierWebhookStatus.OutForDelivery,
                45 => CourierWebhookStatus.Delivered,
                46 or 47 or 48 or 100 => CourierWebhookStatus.DeliveryFailed,
                60 => CourierWebhookStatus.ReturnInTransit,
                65 => CourierWebhookStatus.ReturnReceived,
                _ => (CourierWebhookStatus)(-1),
            };
            return Enum.IsDefined(status);
        }

        string? text = TryGetString(root, "status");
        if (string.IsNullOrWhiteSpace(text))
        {
            status = default;
            return false;
        }

        status = text.Trim().ToUpperInvariant() switch
        {
            "INTRANSIT" or "IN_TRANSIT" or "SH005" => CourierWebhookStatus.InTransit,
            "OUTFORDELIVERY" or "OUT_FOR_DELIVERY" or "SH003" => CourierWebhookStatus.OutForDelivery,
            "DELIVERED" or "SH006" => CourierWebhookStatus.Delivered,
            "DELIVERYFAILED" or "DELIVERY_FAILED" or "FAILED" or "SH033" => CourierWebhookStatus.DeliveryFailed,
            "RETURNINTRANSIT" or "RETURN_IN_TRANSIT" => CourierWebhookStatus.ReturnInTransit,
            "RETURNRECEIVED" or "RETURN_RECEIVED" => CourierWebhookStatus.ReturnReceived,
            _ => (CourierWebhookStatus)(-1),
        };
        return Enum.IsDefined(status);
    }

    private static string? TryGetString(JsonElement root, string propertyName) =>
        root.TryGetProperty(propertyName, out JsonElement element) && element.ValueKind == JsonValueKind.String
            ? element.GetString()
            : null;
}
