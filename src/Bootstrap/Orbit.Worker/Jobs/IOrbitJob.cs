namespace Orbit.Worker.Jobs;

/// <summary>Execution metadata supplied to an <see cref="IOrbitJob"/>.</summary>
public sealed record OrbitJobContext(
    string JobName,
    string ExecutionId,
    string? TraceParent,
    string? TraceState,
    DateTimeOffset StartedAtUtc);

/// <summary>Contract for background jobs executed through <see cref="OrbitJobRunner"/>.</summary>
public interface IOrbitJob
{
    string JobName { get; }

    Task ExecuteAsync(OrbitJobContext context, CancellationToken cancellationToken);
}

/// <summary>
/// Exception indicating a deterministic/permanent job failure that must not be retried by Hangfire.
/// </summary>
public sealed class NonRetryableJobException : Exception
{
    public NonRetryableJobException(string message)
        : base(message)
    {
    }

    public NonRetryableJobException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
