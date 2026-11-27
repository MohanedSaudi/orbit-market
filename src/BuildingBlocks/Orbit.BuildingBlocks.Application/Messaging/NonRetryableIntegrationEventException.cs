using System.Text.RegularExpressions;

namespace Orbit.BuildingBlocks.Application.Messaging;

/// <summary>
/// Signals a permanent, non-retryable integration event processing failure that should route directly
/// to the dead-letter queue with a stable machine-readable <see cref="ReasonCode"/> instead of retrying.
/// </summary>
public sealed partial class NonRetryableIntegrationEventException : Exception
{
    public const string DefaultReasonCode = "non_retryable_handler_error";

    public NonRetryableIntegrationEventException(
        string reasonCode,
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reasonCode);
        string normalized = reasonCode.Trim();
        if (!ReasonCodeRegex().IsMatch(normalized))
        {
            throw new ArgumentException(
                $"Reason code '{reasonCode}' must match ^[a-z0-9_.-]{{1,64}}$.",
                nameof(reasonCode));
        }

        ReasonCode = normalized;
    }

    public NonRetryableIntegrationEventException(string message, Exception? innerException = null)
        : this(DefaultReasonCode, message, innerException)
    {
    }

    public string ReasonCode { get; }

    [GeneratedRegex("^[a-z0-9_.-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex ReasonCodeRegex();
}
