namespace Orbit.Worker.Outbox;

/// <summary>Configuration for <see cref="OutboxPublisherWorker"/> and <see cref="OutboxBatchProcessor"/>.</summary>
public sealed class OutboxPublisherOptions
{
    public const string SectionName = "OutboxPublisher";

    /// <summary>Maximum number of outbox rows locked and published per poll transaction.</summary>
    public int BatchSize { get; init; } = 50;

    /// <summary>Delay between polling sweeps when registered schemas are idle.</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>Upper bound on wall-clock duration spent inside a single batch transaction before committing confirmed rows and releasing locks.</summary>
    public TimeSpan MaxBatchDuration { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Initial schema-level exponential backoff after a broker-wide or full-batch failure.</summary>
    public TimeSpan InitialBackoff { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Maximum schema-level exponential backoff cap.</summary>
    public TimeSpan MaxBackoff { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Symmetric jitter ratio (0.0 to 0.5) applied to computed backoff delays.</summary>
    public double BackoffJitterFactor { get; init; } = 0.2;

    /// <summary>Maximum individual publish attempts before a failing outbox row is quarantined.</summary>
    public int MaxRowAttempts { get; init; } = 5;

    /// <summary>Initial persistent deferral delay before retrying an individually failed outbox row.</summary>
    public TimeSpan RowRetryInitialDelay { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Maximum persistent deferral delay cap for an individually failed outbox row.</summary>
    public TimeSpan RowRetryMaxDelay { get; init; } = TimeSpan.FromMinutes(10);

    public void Validate()
    {
        if (BatchSize is < 1 or > 1000)
        {
            throw new ArgumentOutOfRangeException(nameof(BatchSize), "BatchSize must be between 1 and 1000.");
        }

        if (PollInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(PollInterval), "PollInterval must be greater than zero.");
        }

        if (MaxBatchDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxBatchDuration), "MaxBatchDuration must be greater than zero.");
        }

        if (InitialBackoff <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(InitialBackoff), "InitialBackoff must be greater than zero.");
        }

        if (MaxBackoff < InitialBackoff)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxBackoff), "MaxBackoff must be greater than or equal to InitialBackoff.");
        }

        if (BackoffJitterFactor is < 0.0 or > 0.5 || double.IsNaN(BackoffJitterFactor))
        {
            throw new ArgumentOutOfRangeException(nameof(BackoffJitterFactor), "BackoffJitterFactor must be between 0.0 and 0.5.");
        }

        if (MaxRowAttempts is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxRowAttempts), "MaxRowAttempts must be between 1 and 100.");
        }

        if (RowRetryInitialDelay <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(RowRetryInitialDelay), "RowRetryInitialDelay must be greater than zero.");
        }

        if (RowRetryMaxDelay < RowRetryInitialDelay)
        {
            throw new ArgumentOutOfRangeException(nameof(RowRetryMaxDelay), "RowRetryMaxDelay must be greater than or equal to RowRetryInitialDelay.");
        }
    }
}
