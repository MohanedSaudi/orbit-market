using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Infrastructure;
using Orbit.Modules.Payments.Infrastructure.Providers;

namespace Orbit.Modules.Payments.IntegrationTests.Providers;

public sealed class ProviderWebhookVerifierTests
{
    private const string Secret = "test-paymob-hmac-secret-do-not-log";
    private static readonly DateTimeOffset BaseNow = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("authorized", nameof(ProviderWebhookEventType.Authorized), false)]
    [InlineData("captured", nameof(ProviderWebhookEventType.Captured), true)]
    [InlineData("failed", nameof(ProviderWebhookEventType.Failed), false)]
    [InlineData("voided", nameof(ProviderWebhookEventType.Voided), true)]
    [InlineData("refunded", nameof(ProviderWebhookEventType.Refunded), false)]
    public void Verify_WithValidHmacAndFreshTimestamp_ReturnsNormalizedWebhook(
        string eventType,
        string expectedTypeName,
        bool includePrefix)
    {
        ProviderWebhookEventType expectedType = Enum.Parse<ProviderWebhookEventType>(expectedTypeName);
        Guid intentId = Guid.NewGuid();
        string body = BuildPayload("evt-100", eventType, intentId, "tx-900", 25_000, "EGP");
        string timestamp = BaseNow.AddMinutes(-2).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        string signature = ComputeSignature(Secret, timestamp, body, includePrefix);
        RecordingLogger<ProviderWebhookVerifier> logger = new();
        ProviderWebhookVerifier verifier = CreateVerifier(Secret, BaseNow, logger);

        Result<VerifiedProviderWebhook> result = verifier.Verify(body, signature, timestamp);

        Assert.True(result.IsSuccess);
        Assert.Equal("evt-100", result.Value.ProviderEventId);
        Assert.Equal(expectedType, result.Value.EventType);
        Assert.Equal(intentId, result.Value.PaymentIntentId);
        Assert.Equal("paymob", result.Value.ProviderName);
        Assert.Equal("tx-900", result.Value.ProviderTransactionId);
        Assert.Equal(25_000, result.Value.AmountMinorUnits);
        Assert.Equal("EGP", result.Value.CurrencyCode);
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public void Verify_WithInvalidHmac_ReturnsUnauthorized401AndWritesSecurityLogWithoutSecret()
    {
        string body = BuildPayload("evt-bad-hmac", "captured", Guid.NewGuid(), "tx-1", 10_000, "EGP");
        string timestamp = BaseNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        string badSignature = ComputeSignature("wrong-secret", timestamp, body, includePrefix: true);
        RecordingLogger<ProviderWebhookVerifier> logger = new();
        ProviderWebhookVerifier verifier = CreateVerifier(Secret, BaseNow, logger);

        Result<VerifiedProviderWebhook> result = verifier.Verify(body, badSignature, timestamp);

        AssertUnauthorized401WithSecurityLog(result, logger, "signature_mismatch");
    }

    [Fact]
    public void Verify_WithTimestampOlderThanFiveMinutes_ReturnsUnauthorized401AndWritesSecurityLog()
    {
        string body = BuildPayload("evt-stale", "captured", Guid.NewGuid(), "tx-2", 10_000, "EGP");
        string staleTimestamp = BaseNow.AddMinutes(-5).AddSeconds(-1).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        string signature = ComputeSignature(Secret, staleTimestamp, body, includePrefix: false);
        RecordingLogger<ProviderWebhookVerifier> logger = new();
        ProviderWebhookVerifier verifier = CreateVerifier(Secret, BaseNow, logger);

        Result<VerifiedProviderWebhook> result = verifier.Verify(body, signature, staleTimestamp);

        AssertUnauthorized401WithSecurityLog(result, logger, "stale_timestamp");
    }

    [Fact]
    public void Verify_WithFutureTimestampBeyondFiveMinutes_ReturnsUnauthorized401AndWritesSecurityLog()
    {
        string body = BuildPayload("evt-future", "authorized", Guid.NewGuid(), "tx-3", 10_000, "EGP");
        string futureTimestamp = BaseNow.AddMinutes(5).AddSeconds(1).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        string signature = ComputeSignature(Secret, futureTimestamp, body, includePrefix: false);
        RecordingLogger<ProviderWebhookVerifier> logger = new();
        ProviderWebhookVerifier verifier = CreateVerifier(Secret, BaseNow, logger);

        Result<VerifiedProviderWebhook> result = verifier.Verify(body, signature, futureTimestamp);

        AssertUnauthorized401WithSecurityLog(result, logger, "stale_timestamp");
    }

    [Fact]
    public void Verify_AtExactFiveMinuteBoundary_Succeeds()
    {
        string body = BuildPayload("evt-edge", "captured", Guid.NewGuid(), "tx-edge", 5_000, "EGP");
        string boundaryTimestamp = BaseNow.AddMinutes(-5).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        string signature = ComputeSignature(Secret, boundaryTimestamp, body, includePrefix: false);
        RecordingLogger<ProviderWebhookVerifier> logger = new();
        ProviderWebhookVerifier verifier = CreateVerifier(Secret, BaseNow, logger);

        Result<VerifiedProviderWebhook> result = verifier.Verify(body, signature, boundaryTimestamp);

        Assert.True(result.IsSuccess);
        Assert.Empty(logger.Entries);
    }

    [Theory]
    [InlineData("", "sig", "1796212800", "missing_signing_secret")]
    [InlineData(Secret, null, "1796212800", "missing_signature_header")]
    [InlineData(Secret, "sig", null, "missing_timestamp_header")]
    [InlineData(Secret, "sig", "not-a-number", "invalid_timestamp")]
    [InlineData(Secret, "not-valid-hex!", "1796212800", "invalid_signature_hex")]
    public void Verify_WithMissingOrMalformedAuthInputs_FailsClosedWith401AndSecurityLog(
        string configuredSecret,
        string? signatureHeader,
        string? timestampHeader,
        string expectedReason)
    {
        string body = BuildPayload("evt-malformed", "captured", Guid.NewGuid(), "tx-4", 1_000, "EGP");
        RecordingLogger<ProviderWebhookVerifier> logger = new();
        ProviderWebhookVerifier verifier = CreateVerifier(configuredSecret, BaseNow, logger);

        Result<VerifiedProviderWebhook> result = verifier.Verify(body, signatureHeader, timestampHeader);

        AssertUnauthorized401WithSecurityLog(result, logger, expectedReason);
    }

    [Fact]
    public void Verify_WithValidHmacButMalformedPayload_ReturnsValidationError()
    {
        const string badJson = "{not-json}";
        string timestamp = BaseNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        string signature = ComputeSignature(Secret, timestamp, badJson, includePrefix: false);
        RecordingLogger<ProviderWebhookVerifier> logger = new();
        ProviderWebhookVerifier verifier = CreateVerifier(Secret, BaseNow, logger);

        Result<VerifiedProviderWebhook> result = verifier.Verify(badJson, signature, timestamp);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
        Assert.Empty(logger.Entries);
    }

    private static void AssertUnauthorized401WithSecurityLog(
        Result<VerifiedProviderWebhook> result,
        RecordingLogger<ProviderWebhookVerifier> logger,
        string expectedReason)
    {
        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Unauthorized, result.Error.Type);
        Assert.Equal(401, ProblemDetailsMapper.ToProblemDetails(result).Status);

        RecordingLogEntry warning = Assert.Single(logger.Entries, e => e.Level == LogLevel.Warning);
        Assert.Contains(expectedReason, warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, warning.Message, StringComparison.Ordinal);
    }

    private static ProviderWebhookVerifier CreateVerifier(
        string secret,
        DateTimeOffset now,
        ILogger<ProviderWebhookVerifier> logger)
    {
        IOptions<PaymentsOptions> options = Options.Create(new PaymentsOptions
        {
            WebhookHmacSecret = secret,
            WebhookMaxSkew = TimeSpan.FromMinutes(5),
        });

        return new ProviderWebhookVerifier(options, new FixedTimeProvider(now), logger);
    }

    private static string ComputeSignature(string secret, string timestamp, string body, bool includePrefix)
    {
        byte[] hash = HMACSHA512.HashData(
            Encoding.UTF8.GetBytes(secret),
            Encoding.UTF8.GetBytes($"{timestamp}.{body}"));
        string hex = Convert.ToHexStringLower(hash);
        return includePrefix ? $"sha512={hex}" : hex;
    }

    private static string BuildPayload(
        string eventId,
        string eventType,
        Guid paymentIntentId,
        string transactionId,
        long amountCents,
        string currency) =>
        $$"""
        {
          "event_id": "{{eventId}}",
          "type": "{{eventType}}",
          "occurred_at": "2026-12-02T11:59:00Z",
          "obj": {
            "id": "{{transactionId}}",
            "special_reference": "{{paymentIntentId:D}}",
            "amount_cents": {{amountCents}},
            "currency": "{{currency}}"
          }
        }
        """;

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed record RecordingLogEntry(LogLevel Level, string Message);

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<RecordingLogEntry> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Entries.Add(new RecordingLogEntry(logLevel, formatter(state, exception)));
    }
}
