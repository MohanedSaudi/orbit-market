using System.Text;

namespace Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;

/// <summary>Canonical AMQP header names attached by Orbit's RabbitMQ consumer host and retry/DLQ router.</summary>
public static class ConsumerHeaderNames
{
    public const string RetryCount = "x-orbit-retry-count";

    public const string LastError = "x-orbit-last-error";

    public const string LastErrorType = "x-orbit-last-error-type";

    public const string FailureReason = "x-orbit-failure-reason";

    public const string FailedAt = "x-orbit-failed-at";

    public const string OriginalQueue = "x-orbit-original-queue";

    public const string OriginalRoutingKey = "x-orbit-original-routing-key";

    public const string TraceParent = "traceparent";
}

/// <summary>Stable, low-cardinality machine-readable failure reason codes recorded in DLQ headers, logs, and metrics.</summary>
public static class ConsumerFailureReasons
{
    public const string MalformedJson = "malformed_json";

    public const string InvalidEnvelope = "invalid_envelope";

    public const string UnknownEventType = "unknown_event_type";

    public const string UnsupportedEventVersion = "unsupported_event_version";

    public const string PayloadDeserializationFailed = "payload_deserialization_failed";

    public const string InvalidRetryMetadata = "invalid_retry_metadata";

    public const string MissingHandler = "missing_handler";

    public const string HandlerTransactionViolation = "handler_transaction_violation";

    public const string EventIdentityCollision = "event_identity_collision";

    public const string CommitOutcomeUnknown = "commit_outcome_unknown";

    public const string NonRetryableHandlerError = "non_retryable_handler_error";

    public const string RetriesExhausted = "retries_exhausted";
}

internal static class ConsumerHeaderSanitizer
{
    public const int MaxErrorLength = 512;
    public const int MaxMetadataLength = 128;

    public static string Sanitize(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(Math.Min(value.Length, maxLength));
        foreach (char ch in value.Trim())
        {
            if (builder.Length >= maxLength)
            {
                break;
            }

            builder.Append(char.IsControl(ch) ? ' ' : ch);
        }

        return builder.ToString().Trim();
    }

    public static string? TryReadHeaderString(IDictionary<string, object?>? headers, string key)
    {
        if (headers is null || !headers.TryGetValue(key, out object? raw) || raw is null)
        {
            return null;
        }

        return raw switch
        {
            string s => s,
            byte[] bytes => Encoding.UTF8.GetString(bytes),
            ReadOnlyMemory<byte> mem => Encoding.UTF8.GetString(mem.Span),
            _ => raw.ToString()
        };
    }
}
