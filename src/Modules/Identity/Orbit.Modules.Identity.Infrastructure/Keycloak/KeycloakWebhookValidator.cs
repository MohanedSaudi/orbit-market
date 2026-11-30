using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.Observability;
using Orbit.Modules.Identity.Application.UserProfiles;

namespace Orbit.Modules.Identity.Infrastructure.Keycloak;

internal sealed class KeycloakWebhookValidator(
    IOptions<KeycloakOptions> options,
    IIdentityInbox inbox,
    TimeProvider timeProvider,
    ILogger<KeycloakWebhookValidator> logger) : IKeycloakWebhookValidator
{
    private const string SignaturePrefix = "sha256=";

    public string SignatureHeaderName => options.Value.WebhookSignatureHeader;

    public string TimestampHeaderName => options.Value.WebhookTimestampHeader;

    public WebhookValidationOutcome ValidateSignature(
        string rawBody,
        string? signatureHeader,
        string? timestampHeader)
    {
        ArgumentNullException.ThrowIfNull(rawBody);

        KeycloakOptions cfg = options.Value;
        if (string.IsNullOrWhiteSpace(cfg.WebhookSigningSecret))
        {
            return Reject("missing_signing_secret");
        }

        if (string.IsNullOrWhiteSpace(signatureHeader))
        {
            return Reject("missing_signature_header");
        }

        if (string.IsNullOrWhiteSpace(timestampHeader))
        {
            return Reject("missing_timestamp_header");
        }

        string trimmedTimestamp = timestampHeader.Trim();
        if (!long.TryParse(trimmedTimestamp, NumberStyles.Integer, CultureInfo.InvariantCulture, out long unixSeconds))
        {
            return Reject("invalid_timestamp");
        }

        DateTimeOffset eventTimestamp;
        try
        {
            eventTimestamp = DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
        }
        catch (ArgumentOutOfRangeException)
        {
            return Reject("invalid_timestamp_range");
        }

        TimeSpan skew = (timeProvider.GetUtcNow() - eventTimestamp).Duration();
        if (skew > cfg.WebhookMaxSkew)
        {
            return Reject("stale_timestamp");
        }

        string trimmedSignature = signatureHeader.Trim();
        if (!trimmedSignature.StartsWith(SignaturePrefix, StringComparison.OrdinalIgnoreCase))
        {
            return Reject("invalid_signature_prefix");
        }

        byte[] providedBytes;
        try
        {
            providedBytes = Convert.FromHexString(trimmedSignature[SignaturePrefix.Length..]);
        }
        catch (FormatException)
        {
            return Reject("invalid_signature_hex");
        }

        byte[] keyBytes = Encoding.UTF8.GetBytes(cfg.WebhookSigningSecret);
        byte[] signedPayload = Encoding.UTF8.GetBytes($"{trimmedTimestamp}.{rawBody}");
        byte[] expectedBytes = HMACSHA256.HashData(keyBytes, signedPayload);

        if (providedBytes.Length != expectedBytes.Length ||
            !CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes))
        {
            return Reject("signature_mismatch");
        }

        return WebhookValidationOutcome.Valid;
    }

    public Task<bool> TryAcquireEventAsync(
        KeycloakWebhookEnvelope envelope,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        string aggregateId = string.IsNullOrWhiteSpace(envelope.UserId)
            ? envelope.EventId.ToString("D")
            : envelope.UserId;

        return inbox.TryAcquireAsync(
            envelope.EventId,
            $"keycloak.{envelope.EventType.ToLowerInvariant()}",
            envelope.OccurredAt,
            aggregateId,
            envelope.RawPayload,
            cancellationToken);
    }

    private WebhookValidationOutcome Reject(string reason)
    {
        IdentityTelemetry.Webhooks.Add(
            1,
            new KeyValuePair<string, object?>("outcome", "unauthorized"),
            new KeyValuePair<string, object?>("reason", reason));
        IdentityLog.WebhookRejected(logger, reason);
        return WebhookValidationOutcome.Invalid(UserProfileApplicationErrors.InvalidWebhookSignature);
    }
}
