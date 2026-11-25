using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;

namespace Orbit.Worker.Outbox;

/// <summary>
/// Hosted background worker polling all registered module schemas using <c>FOR UPDATE SKIP LOCKED</c>
/// with independent per-schema bounded exponential backoff (never holding DB locks during backoff).
/// </summary>
public sealed class OutboxPublisherWorker : BackgroundService
{
    private readonly IReadOnlyList<OutboxSchemaRegistration> _registrations;
    private readonly OutboxBatchProcessor _batchProcessor;
    private readonly OutboxPublisherOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<OutboxPublisherWorker> _logger;
    private readonly Dictionary<string, OutboxSchemaBackoffState> _backoffStates;

    public OutboxPublisherWorker(
        IEnumerable<OutboxSchemaRegistration> registrations,
        OutboxBatchProcessor batchProcessor,
        OutboxPublisherOptions options,
        TimeProvider timeProvider,
        ILogger<OutboxPublisherWorker> logger)
    {
        ArgumentNullException.ThrowIfNull(registrations);
        ArgumentNullException.ThrowIfNull(batchProcessor);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);
        options.Validate();

        _registrations = [.. registrations];
        _batchProcessor = batchProcessor;
        _options = options;
        _timeProvider = timeProvider;
        _logger = logger;
        _backoffStates = new Dictionary<string, OutboxSchemaBackoffState>(StringComparer.Ordinal);

        foreach (OutboxSchemaRegistration registration in _registrations)
        {
            if (!_backoffStates.TryAdd(registration.Schema, new OutboxSchemaBackoffState(options)))
            {
                throw new ArgumentException($"Duplicate outbox schema registration '{registration.Schema}'.", nameof(registrations));
            }
        }
    }

    /// <summary>Executes one polling sweep across all registered schemas that are not currently in backoff.</summary>
    public async Task<bool> PollOnceAsync(CancellationToken cancellationToken)
    {
        bool anyWorkDone = false;

        foreach (OutboxSchemaRegistration registration in _registrations)
        {
            cancellationToken.ThrowIfCancellationRequested();

            OutboxSchemaBackoffState backoffState = _backoffStates[registration.Schema];
            DateTimeOffset now = _timeProvider.GetUtcNow();
            if (backoffState.IsInBackoff(now))
            {
                continue;
            }

            try
            {
                OutboxBatchResult result = await _batchProcessor
                    .ProcessBatchAsync(registration, cancellationToken)
                    .ConfigureAwait(false);

                if (result.BrokerFailureOccurred)
                {
                    ScheduleBackoff(registration, backoffState);
                }
                else if (result.PublishedCount == 0 && result.IndividualFailureCount > 0)
                {
                    // All fetched rows failed individually; back off to avoid a tight CPU/DB spin loop.
                    ScheduleBackoff(registration, backoffState);
                }
                else
                {
                    backoffState.Reset();
                    if (result.PublishedCount > 0 || result.FetchedCount == _options.BatchSize)
                    {
                        anyWorkDone = true;
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                OutboxWorkerLog.UnexpectedSchemaPollError(_logger, ex, registration.Schema);
                ScheduleBackoff(registration, backoffState);
            }
        }

        return anyWorkDone;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            bool anyWorkDone = await PollOnceAsync(stoppingToken).ConfigureAwait(false);

            if (!anyWorkDone)
            {
                await Task.Delay(_options.PollInterval, _timeProvider, stoppingToken).ConfigureAwait(false);
            }
        }
    }

    private void ScheduleBackoff(
        OutboxSchemaRegistration registration,
        OutboxSchemaBackoffState backoffState)
    {
        TimeSpan delay = backoffState.RecordFailure(_timeProvider.GetUtcNow());
        MessagingTelemetry.OutboxSchemaBackoffs.Add(
            1,
            new KeyValuePair<string, object?>("orbit.messaging.module", registration.Module));
        OutboxWorkerLog.SchemaBackoffScheduled(_logger, registration.Schema, delay.TotalMilliseconds, backoffState.ConsecutiveFailures);
    }
}
