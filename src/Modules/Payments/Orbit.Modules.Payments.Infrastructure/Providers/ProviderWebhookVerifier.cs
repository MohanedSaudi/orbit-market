using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;

namespace Orbit.Modules.Payments.Infrastructure.Providers;

internal sealed class ProviderWebhookVerifier(
    IOptions<PaymentsOptions> options,
    TimeProvider timeProvider,
    ILogger<ProviderWebhookVerifier> logger) : IProviderWebhookVerifier
{
    private const string SignaturePrefix = "sha512=";

    public string SignatureHeaderName => options.Value.WebhookSignatureHeader;

    public string TimestampHeaderName => options.Value.WebhookTimestampHeader;

    public Result<VerifiedProviderWebhook> Verify(
        string rawBody,
        string? signatureHeader,
        string? timestampHeader)
    {
        ArgumentNullException.ThrowIfNull(rawBody);

        PaymentsOptions cfg = options.Value;
        if (string.IsNullOrWhiteSpace(cfg.WebhookHmacSecret))
        {
            return Reject("missing_signing_secret", "Payments.WebhookSecretNotConfigured", "Payment webhook verification is not configured.");
        }

        if (string.IsNullOrWhiteSpace(signatureHeader))
        {
            return Reject("missing_signature_header", "Payments.InvalidWebhookSignature", "Provider webhook signature header is missing.");
        }

        if (string.IsNullOrWhiteSpace(timestampHeader))
        {
            return Reject("missing_timestamp_header", "Payments.WebhookTimestampExpired", "Provider webhook timestamp header is missing.");
        }

        string trimmedTimestamp = timestampHeader.Trim();
        if (!long.TryParse(trimmedTimestamp, NumberStyles.Integer, CultureInfo.InvariantCulture, out long unixSeconds))
        {
            return Reject("invalid_timestamp", "Payments.WebhookTimestampExpired", "Provider webhook timestamp header is invalid.");
        }

        DateTimeOffset eventTimestamp;
        try
        {
            eventTimestamp = DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
        }
        catch (ArgumentOutOfRangeException)
        {
            return Reject("invalid_timestamp_range", "Payments.WebhookTimestampExpired", "Provider webhook timestamp is out of range.");
        }

        TimeSpan skew = (timeProvider.GetUtcNow() - eventTimestamp).Duration();
        if (skew > cfg.WebhookMaxSkew)
        {
            return Reject("stale_timestamp", "Payments.WebhookTimestampExpired", "Provider webhook timestamp is outside the allowed 5-minute replay window.");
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
            return Reject("invalid_signature_hex", "Payments.InvalidWebhookSignature", "Provider webhook signature format is invalid.");
        }

        byte[] keyBytes = Encoding.UTF8.GetBytes(cfg.WebhookHmacSecret);
        byte[] signedPayload = Encoding.UTF8.GetBytes($"{trimmedTimestamp}.{rawBody}");
        byte[] expectedBytes = HMACSHA512.HashData(keyBytes, signedPayload);

        if (providedBytes.Length != expectedBytes.Length
            || !CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes))
        {
            return Reject("signature_mismatch", "Payments.InvalidWebhookSignature", "Provider webhook signature verification failed.");
        }

        Result<VerifiedProviderWebhook> mapped = ProviderModelMapper.ParseWebhook(rawBody, eventTimestamp);
        if (mapped.IsSuccess)
        {
            PaymentsProviderTelemetry.WebhookVerifications.Add(
                1,
                new KeyValuePair<string, object?>("provider", ProviderModelMapper.PaymobProviderName),
                new KeyValuePair<string, object?>("outcome", "verified"));
        }

        return mapped;
    }

    private Error Reject(string reason, string errorCode, string description)
    {
        PaymentsProviderTelemetry.WebhookVerifications.Add(
            1,
            new KeyValuePair<string, object?>("provider", ProviderModelMapper.PaymobProviderName),
            new KeyValuePair<string, object?>("outcome", "unauthorized"),
            new KeyValuePair<string, object?>("reason", reason));
        PaymentsProviderTelemetry.WebhookRejected(logger, ProviderModelMapper.PaymobProviderName, reason);
        return Error.Unauthorized(errorCode, description);
    }
}
