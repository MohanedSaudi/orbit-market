using System.Collections.Concurrent;
using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;
using Orbit.BuildingBlocks.Infrastructure.Persistence;

using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;

namespace Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;

/// <summary>
/// In-house <c>RabbitMQ.Client</c> v7 consumer host (<see cref="BackgroundService"/>) owning one PostgreSQL
/// transaction per delivery (EF Core or Dapper), Model A transactional inbox deduplication with identity-collision
/// verification, <c>CommitOutcomeUnknown</c> fresh-connection recovery, 5-stage exponential retry → DLQ routing,
/// critical infrastructure failure suspension, single-owner broker recovery, W3C <c>traceparent</c> propagation,
/// and true simultaneous bounded concurrency with graceful drain.
/// </summary>
public sealed class RabbitMqConsumerHost : BackgroundService, IAsyncDisposable
{
    private static readonly JsonSerializerOptions PayloadSerializerOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly MethodInfo DispatchTypedMethod = typeof(RabbitMqConsumerHost)
        .GetMethod(nameof(DispatchHandlersForModuleAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    private readonly IRabbitMqConnectionProvider _connectionProvider;
    private readonly RabbitMqConsumerOptions _options;
    private readonly List<ConsumerQueueRegistration> _registrations;
    private readonly IIntegrationEventTypeRegistry _eventTypeRegistry;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IIntegrationEventEnvelopeSerializer _envelopeSerializer;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<RabbitMqConsumerHost> _logger;
    private readonly TransactionalInboxGate _inboxGate;
    private readonly ConsumerRetryRouter _retryRouter;
    private readonly Func<IChannel, CancellationToken, Task>? _beforeAckHookAsync;
    private readonly Func<Guid, CancellationToken, Task>? _afterCommitBeforeReturnHookAsync;
    private readonly ConcurrentDictionary<Type, Func<IServiceProvider, string, IntegrationEventEnvelope, object, int, string?, CancellationToken, Task<int>>> _dispatcherCache = [];
    private readonly ConcurrentDictionary<string, string> _faultedQueues = new(StringComparer.Ordinal);
    private readonly TaskCompletionSource _readyTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _readyQueueCount;
    private int _disposed;

    public RabbitMqConsumerHost(
        IRabbitMqConnectionProvider connectionProvider,
        RabbitMqOptions rabbitMqOptions,
        RabbitMqConsumerOptions consumerOptions,
        IEnumerable<ConsumerQueueRegistration> registrations,
        IIntegrationEventTypeRegistry eventTypeRegistry,
        IServiceScopeFactory scopeFactory,
        IIntegrationEventEnvelopeSerializer envelopeSerializer,
        TimeProvider timeProvider,
        ILogger<RabbitMqConsumerHost> logger)
        : this(
            connectionProvider,
            rabbitMqOptions,
            consumerOptions,
            registrations,
            eventTypeRegistry,
            scopeFactory,
            envelopeSerializer,
            timeProvider,
            logger,
            beforeAckHookAsync: null,
            afterCommitBeforeReturnHookAsync: null)
    {
    }

    internal RabbitMqConsumerHost(
        IRabbitMqConnectionProvider connectionProvider,
        RabbitMqOptions rabbitMqOptions,
        RabbitMqConsumerOptions consumerOptions,
        IEnumerable<ConsumerQueueRegistration> registrations,
        IIntegrationEventTypeRegistry eventTypeRegistry,
        IServiceScopeFactory scopeFactory,
        IIntegrationEventEnvelopeSerializer envelopeSerializer,
        TimeProvider timeProvider,
        ILogger<RabbitMqConsumerHost> logger,
        Func<IChannel, CancellationToken, Task>? beforeAckHookAsync = null,
        Func<Guid, CancellationToken, Task>? afterCommitBeforeReturnHookAsync = null)
    {
        ArgumentNullException.ThrowIfNull(connectionProvider);
        ArgumentNullException.ThrowIfNull(rabbitMqOptions);
        ArgumentNullException.ThrowIfNull(consumerOptions);
        ArgumentNullException.ThrowIfNull(registrations);
        ArgumentNullException.ThrowIfNull(eventTypeRegistry);
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(envelopeSerializer);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        rabbitMqOptions.Validate();
        List<ConsumerQueueRegistration> registrationList = [.. registrations];
        ConsumerRegistrationValidator.Validate(consumerOptions, registrationList);

        _connectionProvider = connectionProvider;
        _options = consumerOptions;
        _registrations = registrationList;
        _eventTypeRegistry = eventTypeRegistry;
        _scopeFactory = scopeFactory;
        _envelopeSerializer = envelopeSerializer;
        _timeProvider = timeProvider;
        _logger = logger;
        _beforeAckHookAsync = beforeAckHookAsync;
        _afterCommitBeforeReturnHookAsync = afterCommitBeforeReturnHookAsync;
        _inboxGate = new TransactionalInboxGate(timeProvider);
        _retryRouter = new ConsumerRetryRouter(connectionProvider, rabbitMqOptions, consumerOptions, timeProvider);
    }

    /// <summary>
    /// Queues suspended due to critical runtime configuration or invariant failures (e.g. missing handler,
    /// transaction ownership violation, or inbox <c>EventId</c> collision) so valid business messages are preserved
    /// instead of drained to DLQ.
    /// </summary>
    public IReadOnlyDictionary<string, string> FaultedQueues => _faultedQueues;

    /// <summary>Completes once all registered consumer queues have bound and begun consuming.</summary>
    public Task WaitUntilReadyAsync(CancellationToken cancellationToken) =>
        _readyTcs.Task.WaitAsync(cancellationToken);

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await ValidateRegisteredTransactionInfrastructureAsync(cancellationToken).ConfigureAwait(false);
        if (_options.ValidateTopologyOnStartup)
        {
            await ValidateBrokerTopologyAsync(cancellationToken).ConfigureAwait(false);
        }

        await base.StartAsync(cancellationToken).ConfigureAwait(false);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        Task[] runners = [.. _registrations.Select(reg => RunQueueLoopAsync(reg, stoppingToken))];
        await Task.WhenAll(runners).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _retryRouter.DisposeAsync().ConfigureAwait(false);
        base.Dispose();
    }

    private async Task ValidateRegisteredTransactionInfrastructureAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        IServiceProvider sp = scope.ServiceProvider;

        _ = sp.GetRequiredService<ConsumerTransactionAccessor>();
        _ = sp.GetRequiredService<ConsumerOutboxContext>();

        foreach (ConsumerQueueRegistration registration in _registrations)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (registration.TransactionMode == ConsumerTransactionMode.EfCore)
            {
                object? resolved = sp.GetService(registration.DbContextType!);
                if (resolved is not ModuleDbContextBase dbContext)
                {
                    throw new InvalidOperationException(
                        $"Consumer queue '{registration.QueueName}' could not resolve DbContext '{registration.DbContextType!.Name}' from DI.");
                }

                if (!string.Equals(dbContext.Schema, registration.Schema, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"Consumer queue '{registration.QueueName}' registered schema '{registration.Schema}', but '{registration.DbContextType!.Name}' uses schema '{dbContext.Schema}'.");
                }

                if (dbContext.Database.CreateExecutionStrategy().RetriesOnFailure)
                {
                    throw new InvalidOperationException(
                        $"Consumer queue '{registration.QueueName}' uses '{registration.DbContextType!.Name}' with a retrying EF Core execution strategy enabled. " +
                        "Explicitly owned consumer inbox transactions cannot run under a retrying execution strategy because retries would violate single-transaction ownership.");
                }
            }
            else if (registration.ConnectionFactory is null && sp.GetService<IDbConnectionFactory>() is null)
            {
                throw new InvalidOperationException(
                    $"Consumer queue '{registration.QueueName}' uses Dapper mode, but no IDbConnectionFactory was supplied or registered in DI.");
            }

            if (_options.ValidateHandlersOnStartup)
            {
                ValidateStartupHandlersForQueue(sp, registration);
            }
        }
    }

    private void ValidateStartupHandlersForQueue(IServiceProvider sp, ConsumerQueueRegistration registration)
    {
        foreach ((IntegrationEventTypeKey key, Type payloadType) in _eventTypeRegistry.Registrations)
        {
            bool matchesQueue = registration.RoutingKeys.Any(rk => AmqpTopicPatternMatcher.PatternsOverlap(rk, key.EventType));
            if (!matchesQueue)
            {
                continue;
            }

            Type handlerServiceType = typeof(IIntegrationEventHandler<>).MakeGenericType(payloadType);
            bool hasModuleHandler = sp.GetServices(handlerServiceType)
                .Any(h => h is not null && IsHandlerOwnedByModule(h.GetType(), registration.ConsumerModule));
            if (!hasModuleHandler)
            {
                throw new InvalidOperationException(
                    $"Startup configuration error for consumer queue '{registration.QueueName}': registered event '{key.EventType}' v{key.Version} " +
                    $"('{payloadType.Name}') matches queue routing keys, but no IIntegrationEventHandler<{payloadType.Name}> for module '{registration.ConsumerModule}' is registered in DI.");
            }
        }
    }

    private async Task ValidateBrokerTopologyAsync(CancellationToken cancellationToken)
    {
        foreach (ConsumerQueueRegistration registration in _registrations)
        {
            IReadOnlyList<RetryQueueStage> stages = registration.RetryStagesOverride ?? _options.RetryStages;
            List<string> expectedQueues = [registration.QueueName, $"{registration.QueueName}.dlq"];
            foreach (RetryQueueStage stage in stages)
            {
                expectedQueues.Add($"{registration.QueueName}{stage.Suffix}");
            }

            foreach (string queueName in expectedQueues)
            {
                await using IChannel channel = await _connectionProvider.CreateChannelAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    _ = await channel.QueueDeclarePassiveAsync(queueName, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationInterruptedException ex)
                {
                    throw new InvalidOperationException(
                        $"Startup topology verification failed for consumer queue '{registration.QueueName}': expected RabbitMQ queue '{queueName}' does not exist or is inaccessible.",
                        ex);
                }
            }
        }
    }

    private async Task RunQueueLoopAsync(ConsumerQueueRegistration registration, CancellationToken stoppingToken)
    {
        ushort prefetch = registration.PrefetchCountOverride ?? _options.PrefetchCount;
        int maxConcurrency = registration.MaxConcurrencyOverride ?? _options.MaxConcurrency;
        IReadOnlyList<RetryQueueStage> retryStages = registration.RetryStagesOverride ?? _options.RetryStages;

        bool markedReady = false;
        int consecutiveFailures = 0;

        using var queueSuspendCts = new CancellationTokenSource();
        using var queueRunCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, queueSuspendCts.Token);

        while (!queueRunCts.IsCancellationRequested)
        {
            IChannel? channel = null;
            string? consumerTag = null;
            using var concurrencyGate = new SemaphoreSlim(maxConcurrency, maxConcurrency);
            using var channelAckLock = new SemaphoreSlim(1, 1);
            using var drainAbortCts = new CancellationTokenSource();
            var inFlight = new ConcurrentDictionary<ulong, Task>();
            var channelInvalidatedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            try
            {
                channel = await _connectionProvider.CreateChannelAsync(queueRunCts.Token).ConfigureAwait(false);
                await channel.BasicQosAsync(0, prefetch, global: false, cancellationToken: queueRunCts.Token).ConfigureAwait(false);

                channel.ChannelShutdownAsync += (_, args) =>
                {
                    if (!queueRunCts.IsCancellationRequested)
                    {
                        TimeSpan backoff = ComputeBackoff(consecutiveFailures + 1);
                        ConsumerLog.ConsumerChannelClosed(_logger, registration.QueueName, args.ReplyCode, args.ReplyText, backoff.TotalMilliseconds);
                    }

                    channelInvalidatedTcs.TrySetResult();
                    return Task.CompletedTask;
                };

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.UnregisteredAsync += (_, args) =>
                {
                    if (!queueRunCts.IsCancellationRequested)
                    {
                        string tag = args.ConsumerTags.FirstOrDefault() ?? string.Empty;
                        ConsumerLog.BrokerCancelledConsumer(_logger, tag, registration.QueueName);
                    }

                    channelInvalidatedTcs.TrySetResult();
                    return Task.CompletedTask;
                };

                consumer.ReceivedAsync += (_, args) =>
                {
                    // Copy body bytes and headers synchronously before returning so RabbitMQ.Client v7 buffer reuse cannot corrupt them.
                    DeliverySnapshot snapshot = CaptureSnapshot(args);

                    if (queueRunCts.IsCancellationRequested)
                    {
                        return Task.CompletedTask;
                    }

                    // Dispatch onto ThreadPool so MaxConcurrency enables true simultaneous handler execution even when
                    // RabbitMqConnectionProvider uses ConnectionFactory default ConsumerDispatchConcurrency = 1.
                    IChannel originatingChannel = channel;
                    Task task = Task.Run(
                        () => ProcessDeliveryGuardedAsync(
                            registration,
                            originatingChannel,
                            channelAckLock,
                            concurrencyGate,
                            retryStages,
                            snapshot,
                            queueSuspendCts,
                            queueRunCts.Token,
                            stoppingToken,
                            drainAbortCts.Token),
                        CancellationToken.None);

                    inFlight[snapshot.DeliveryTag] = task;
                    _ = task.ContinueWith(
                        static (_, state) =>
                        {
                            var (dict, tag) = ((ConcurrentDictionary<ulong, Task>, ulong))state!;
                            dict.TryRemove(tag, out Task? _);
                        },
                        (inFlight, snapshot.DeliveryTag),
                        CancellationToken.None,
                        TaskContinuationOptions.ExecuteSynchronously,
                        TaskScheduler.Default);

                    return Task.CompletedTask;
                };

                consumerTag = await channel.BasicConsumeAsync(
                    queue: registration.QueueName,
                    autoAck: false,
                    consumer: consumer,
                    cancellationToken: queueRunCts.Token).ConfigureAwait(false);

                consecutiveFailures = 0;
                ConsumerLog.ConsumerStarted(_logger, registration.QueueName, registration.ConsumerModule, registration.Schema, prefetch, maxConcurrency);

                if (!markedReady)
                {
                    markedReady = true;
                    if (Interlocked.Increment(ref _readyQueueCount) == _registrations.Count)
                    {
                        _readyTcs.TrySetResult();
                    }
                }

                // Wait until host shutdown, queue suspension, channel shutdown, or broker-initiated cancel.
                await WaitForCancellationOrSignalAsync(channelInvalidatedTcs.Task, queueRunCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (queueRunCts.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                consecutiveFailures++;
                TimeSpan backoff = ComputeBackoff(consecutiveFailures);
                ConsumerLog.ConsumerRecoveryError(_logger, ex, registration.QueueName, backoff.TotalMilliseconds);

                try
                {
                    await Task.Delay(backoff, _timeProvider, queueRunCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (queueRunCts.IsCancellationRequested)
                {
                    break;
                }
            }
            finally
            {
                // 1. Stop receiving new messages BEFORE draining active handlers.
                if (channel is { IsOpen: true } && !string.IsNullOrEmpty(consumerTag))
                {
                    try
                    {
                        await channel.BasicCancelAsync(consumerTag, noWait: false, CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (Exception)
                    {
                        // Channel may already be closing/closed during shutdown or recovery.
                    }
                }

                // 2. Drain active in-flight handlers within GracefulDrainTimeout; on timeout request cooperative cancellation
                // and wait for handlers to roll back & exit cleanly before closing the channel.
                Task[] activeTasks = [.. inFlight.Values];
                if (activeTasks.Length > 0)
                {
                    try
                    {
                        await Task.WhenAll(activeTasks)
                            .WaitAsync(_options.GracefulDrainTimeout, _timeProvider, CancellationToken.None)
                            .ConfigureAwait(false);
                    }
                    catch (TimeoutException)
                    {
                        ConsumerLog.GracefulDrainTimedOut(_logger, registration.QueueName, _options.GracefulDrainTimeout.TotalMilliseconds, inFlight.Count);
                        await drainAbortCts.CancelAsync().ConfigureAwait(false);

                        try
                        {
                            await Task.WhenAll(activeTasks)
                                .WaitAsync(TimeSpan.FromSeconds(5), _timeProvider, CancellationToken.None)
                                .ConfigureAwait(false);
                        }
                        catch (Exception)
                        {
                            // Best-effort post-cancel cleanup before closing the channel so broker recovers unacked messages.
                        }
                    }
                    catch (Exception)
                    {
                        // Individual delivery errors are already handled inside ProcessDeliveryGuardedAsync.
                    }
                }

                // 3. ALWAYS dispose the old IChannel BEFORE any recovery attempt so AutorecoveringConnection's
                // TopologyRecovery cannot resurrect a duplicate consumer on this channel!
                if (channel is not null)
                {
                    try
                    {
                        await channel.DisposeAsync().ConfigureAwait(false);
                    }
                    catch (Exception)
                    {
                        // Best-effort channel disposal.
                    }
                }
            }

            if (!queueRunCts.IsCancellationRequested)
            {
                consecutiveFailures++;
                TimeSpan backoff = ComputeBackoff(consecutiveFailures);
                try
                {
                    await Task.Delay(backoff, _timeProvider, queueRunCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (queueRunCts.IsCancellationRequested)
                {
                    break;
                }
            }
        }
    }

    private async Task ProcessDeliveryGuardedAsync(
        ConsumerQueueRegistration registration,
        IChannel originatingChannel,
        SemaphoreSlim channelAckLock,
        SemaphoreSlim concurrencyGate,
        IReadOnlyList<RetryQueueStage> retryStages,
        DeliverySnapshot delivery,
        CancellationTokenSource queueSuspendCts,
        CancellationToken queueRunToken,
        CancellationToken stoppingToken,
        CancellationToken drainAbortToken)
    {
        bool gateAcquired = false;
        try
        {
            // Queued deliveries that have NOT yet started must abort waiting on shutdown/suspension instead of
            // beginning new transactions during the graceful drain window.
            await concurrencyGate.WaitAsync(queueRunToken).ConfigureAwait(false);
            gateAcquired = true;

            if (queueRunToken.IsCancellationRequested)
            {
                await TryNackRequeueAsync(originatingChannel, channelAckLock, delivery.DeliveryTag, CancellationToken.None).ConfigureAwait(false);
                return;
            }

            await ProcessDeliveryAsync(
                registration,
                originatingChannel,
                channelAckLock,
                retryStages,
                delivery,
                queueSuspendCts,
                stoppingToken,
                drainAbortToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (queueRunToken.IsCancellationRequested || stoppingToken.IsCancellationRequested || drainAbortToken.IsCancellationRequested)
        {
            ConsumerLog.DeliveryCancelledByShutdown(_logger, registration.QueueName);
            await TryNackRequeueAsync(originatingChannel, channelAckLock, delivery.DeliveryTag, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            if (gateAcquired)
            {
                concurrencyGate.Release();
            }
        }
    }

    private async Task ProcessDeliveryAsync(
        ConsumerQueueRegistration registration,
        IChannel originatingChannel,
        SemaphoreSlim channelAckLock,
        IReadOnlyList<RetryQueueStage> retryStages,
        DeliverySnapshot delivery,
        CancellationTokenSource queueSuspendCts,
        CancellationToken stoppingToken,
        CancellationToken drainAbortToken)
    {
        long deliveryStart = _timeProvider.GetTimestamp();
        var moduleTag = new KeyValuePair<string, object?>("orbit.messaging.module", registration.ConsumerModule);
        var queueTag = new KeyValuePair<string, object?>("orbit.messaging.queue", registration.QueueName);

        MessagingConsumerTelemetry.MessagesInFlight.Add(1, moduleTag, queueTag);

        string? amqpTraceParent = ConsumerHeaderSanitizer.TryReadHeaderString(delivery.Headers, ConsumerHeaderNames.TraceParent);
        Activity? activity = StartConsumerActivity(registration, delivery, amqpTraceParent, envelope: null);

        string resolvedEventType = "unknown";
        string resolvedEventIdText = delivery.MessageId ?? "unknown";
        string? effectiveTraceParent = TraceContextResolver.ResolveOutgoingTraceParent(activity, amqpTraceParent);

        try
        {
            // 1. Validate retry-count header (malformed/negative/overflow -> direct poison DLQ).
            if (!ConsumerRetryRouter.TryParseRetryCount(delivery.Headers, retryStages.Count, out int retryCount))
            {
                var ex = new InvalidOperationException("Invalid or out-of-range x-orbit-retry-count header.");
                await DeadLetterPoisonAsync(
                    registration, originatingChannel, channelAckLock, delivery, 0,
                    ConsumerFailureReasons.InvalidRetryMetadata, resolvedEventType, resolvedEventIdText, effectiveTraceParent, ex,
                    stoppingToken).ConfigureAwait(false);
                return;
            }

            int attempt = retryCount + 1;
            activity?.SetTag("orbit.messaging.attempt", attempt);

            // 2. Deserialize & validate envelope (malformed JSON / invalid fields -> direct poison DLQ preserving raw bytes).
            IntegrationEventEnvelope envelope;
            try
            {
                envelope = _envelopeSerializer.DeserializeEnvelope(delivery.Body);
                ValidateEnvelopeFields(envelope);
            }
            catch (MessageSerializationException ex)
            {
                await DeadLetterPoisonAsync(
                    registration, originatingChannel, channelAckLock, delivery, retryCount,
                    ConsumerFailureReasons.MalformedJson, resolvedEventType, resolvedEventIdText, effectiveTraceParent, ex,
                    stoppingToken).ConfigureAwait(false);
                return;
            }
            catch (ArgumentException ex)
            {
                await DeadLetterPoisonAsync(
                    registration, originatingChannel, channelAckLock, delivery, retryCount,
                    ConsumerFailureReasons.InvalidEnvelope, resolvedEventType, resolvedEventIdText, effectiveTraceParent, ex,
                    stoppingToken).ConfigureAwait(false);
                return;
            }

            resolvedEventType = envelope.Type;
            resolvedEventIdText = envelope.EventId.ToString("D");

            // Fall back to envelope.TraceParent if AMQP header had no valid traceparent.
            if (string.IsNullOrWhiteSpace(amqpTraceParent) && !string.IsNullOrWhiteSpace(envelope.TraceParent))
            {
                activity?.Dispose();
                activity = StartConsumerActivity(registration, delivery, envelope.TraceParent, envelope);
                effectiveTraceParent = TraceContextResolver.ResolveOutgoingTraceParent(activity, envelope.TraceParent);
            }
            else
            {
                effectiveTraceParent = TraceContextResolver.ResolveOutgoingTraceParent(activity, amqpTraceParent ?? envelope.TraceParent);
                EnrichActivityWithEnvelope(activity, envelope, attempt);
            }

            // 3. Resolve stable Contracts event type + version (never CLR / reflection activation).
            if (!_eventTypeRegistry.TryResolve(envelope.Type, envelope.Version, out Type? payloadType))
            {
                string reason = _eventTypeRegistry.IsKnownEventType(envelope.Type)
                    ? ConsumerFailureReasons.UnsupportedEventVersion
                    : ConsumerFailureReasons.UnknownEventType;
                var ex = new InvalidOperationException($"Event '{envelope.Type}' v{envelope.Version} is not registered ({reason}).");
                await DeadLetterPoisonAsync(
                    registration, originatingChannel, channelAckLock, delivery, retryCount,
                    reason, resolvedEventType, resolvedEventIdText, effectiveTraceParent, ex,
                    stoppingToken).ConfigureAwait(false);
                return;
            }

            // 4. Deserialize typed payload JSON.
            object? typedPayload;
            try
            {
                typedPayload = JsonSerializer.Deserialize(envelope.Payload, payloadType, PayloadSerializerOptions);
                if (typedPayload is null)
                {
                    throw new JsonException($"Deserialized payload for '{envelope.Type}' v{envelope.Version} was null.");
                }
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                await DeadLetterPoisonAsync(
                    registration, originatingChannel, channelAckLock, delivery, retryCount,
                    ConsumerFailureReasons.PayloadDeserializationFailed, resolvedEventType, resolvedEventIdText, effectiveTraceParent, ex,
                    stoppingToken).ConfigureAwait(false);
                return;
            }

            // 5. Execute single consumer-owned PostgreSQL transaction (inbox gate + all module handlers + SaveChanges + Commit).
            // Linked to drainAbortToken (NOT stoppingToken) so active handlers get the full GracefulDrainTimeout to finish cleanly.
            using var executionCts = CancellationTokenSource.CreateLinkedTokenSource(drainAbortToken);
            executionCts.CancelAfter(_options.HandlerExecutionTimeout);

            var eventTypeTag = new KeyValuePair<string, object?>("orbit.messaging.event_type", envelope.Type);

            try
            {
                PipelineExecutionOutcome outcome = await ExecuteTransactionalPipelineAsync(
                    registration,
                    envelope,
                    payloadType,
                    typedPayload,
                    retryCount,
                    effectiveTraceParent,
                    executionCts.Token).ConfigureAwait(false);

                if (outcome == PipelineExecutionOutcome.Processed)
                {
                    activity?.SetTag("orbit.messaging.duplicate", false);
                    MessagingConsumerTelemetry.MessagesConsumed.Add(
                        1,
                        moduleTag,
                        queueTag,
                        eventTypeTag,
                        new KeyValuePair<string, object?>("orbit.messaging.outcome", "processed"));
                    ConsumerLog.EventCommitted(_logger, envelope.EventId, envelope.Type, registration.QueueName, registration.Schema, attempt);
                }
                else
                {
                    activity?.SetTag("orbit.messaging.duplicate", true);
                    MessagingConsumerTelemetry.MessagesDuplicates.Add(1, moduleTag, queueTag, eventTypeTag);
                    MessagingConsumerTelemetry.MessagesConsumed.Add(
                        1,
                        moduleTag,
                        queueTag,
                        eventTypeTag,
                        new KeyValuePair<string, object?>("orbit.messaging.outcome", "duplicate"));
                    ConsumerLog.DuplicateSkipped(_logger, envelope.EventId, envelope.Type, registration.QueueName, registration.Schema);
                }

                // ACK strictly on the originating delivery channel ONLY AFTER PostgreSQL commit succeeds.
                // A committed DB tx followed by ACK failure is recorded as consumed + ack.failed (NEVER failed business tx).
                try
                {
                    if (_beforeAckHookAsync is not null)
                    {
                        await _beforeAckHookAsync(originatingChannel, CancellationToken.None).ConfigureAwait(false);
                    }

                    await AckDeliveryAsync(originatingChannel, channelAckLock, delivery.DeliveryTag, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception ackEx)
                {
                    MessagingConsumerTelemetry.AckFailures.Add(
                        1,
                        moduleTag,
                        queueTag,
                        eventTypeTag,
                        new KeyValuePair<string, object?>("orbit.messaging.ack_phase", "post_commit"));
                    ConsumerLog.AckFailedAfterCommit(_logger, ackEx, envelope.EventId, registration.QueueName);
                }
            }
            catch (AmbiguousCommitOutcomeException ex)
            {
                // CommitAsync threw after PostgreSQL may have committed WAL.
                // Do NOT assume rollback and do NOT consume normal business retry budget!
                activity?.SetStatus(ActivityStatusCode.Error, ConsumerFailureReasons.CommitOutcomeUnknown);
                await HandleAmbiguousCommitOutcomeAsync(
                    registration,
                    originatingChannel,
                    channelAckLock,
                    delivery,
                    envelope,
                    ex,
                    queueSuspendCts,
                    stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (drainAbortToken.IsCancellationRequested || (stoppingToken.IsCancellationRequested && !executionCts.IsCancellationRequested))
            {
                // Host shutdown cancellation is NEVER classified as a business failure and NEVER consumes retry budget.
                ConsumerLog.DeliveryCancelledByShutdown(_logger, registration.QueueName);
                await TryNackRequeueAsync(originatingChannel, channelAckLock, delivery.DeliveryTag, CancellationToken.None).ConfigureAwait(false);
            }
            catch (MissingIntegrationEventHandlerException ex)
            {
                await HandleCriticalInfrastructureFailureAsync(
                    registration,
                    originatingChannel,
                    channelAckLock,
                    delivery,
                    ConsumerFailureReasons.MissingHandler,
                    resolvedEventType,
                    resolvedEventIdText,
                    ex,
                    queueSuspendCts,
                    CancellationToken.None).ConfigureAwait(false);
            }
            catch (HandlerTransactionViolationException ex)
            {
                MessagingConsumerTelemetry.TransactionViolations.Add(1, moduleTag, queueTag, eventTypeTag);
                await HandleCriticalInfrastructureFailureAsync(
                    registration,
                    originatingChannel,
                    channelAckLock,
                    delivery,
                    ConsumerFailureReasons.HandlerTransactionViolation,
                    resolvedEventType,
                    resolvedEventIdText,
                    ex,
                    queueSuspendCts,
                    CancellationToken.None).ConfigureAwait(false);
            }
            catch (EventIdentityCollisionException ex)
            {
                MessagingConsumerTelemetry.IdentityCollisions.Add(1, moduleTag, queueTag, eventTypeTag);
                await HandleCriticalInfrastructureFailureAsync(
                    registration,
                    originatingChannel,
                    channelAckLock,
                    delivery,
                    ConsumerFailureReasons.EventIdentityCollision,
                    resolvedEventType,
                    resolvedEventIdText,
                    ex,
                    queueSuspendCts,
                    CancellationToken.None).ConfigureAwait(false);
            }
            catch (NonRetryableIntegrationEventException ex)
            {
                await DeadLetterPoisonAsync(
                    registration, originatingChannel, channelAckLock, delivery, retryCount,
                    ex.ReasonCode, resolvedEventType, resolvedEventIdText, effectiveTraceParent, ex,
                    stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                // Transaction is ALREADY rolled back and disposed before reaching here!
                activity?.SetStatus(ActivityStatusCode.Error, ex.GetType().Name);
                MessagingConsumerTelemetry.MessagesFailed.Add(
                    1,
                    moduleTag,
                    queueTag,
                    eventTypeTag,
                    new KeyValuePair<string, object?>("orbit.messaging.category", "business"));

                await HandleRetryableFailureAsync(
                    registration,
                    originatingChannel,
                    channelAckLock,
                    retryStages,
                    delivery,
                    retryCount,
                    resolvedEventType,
                    resolvedEventIdText,
                    effectiveTraceParent,
                    ex,
                    stoppingToken).ConfigureAwait(false);
            }
        }
        finally
        {
            double elapsedMs = _timeProvider.GetElapsedTime(deliveryStart).TotalMilliseconds;
            MessagingConsumerTelemetry.ProcessingDurationMs.Record(
                elapsedMs,
                moduleTag,
                queueTag,
                new KeyValuePair<string, object?>("orbit.messaging.event_type", resolvedEventType));
            MessagingConsumerTelemetry.MessagesInFlight.Add(-1, moduleTag, queueTag);
            activity?.Dispose();
        }
    }

    private async Task<PipelineExecutionOutcome> ExecuteTransactionalPipelineAsync(
        ConsumerQueueRegistration registration,
        IntegrationEventEnvelope envelope,
        Type payloadType,
        object typedPayload,
        int retryCount,
        string? traceParent,
        CancellationToken cancellationToken)
    {
        long txStart = _timeProvider.GetTimestamp();
        int commandTimeoutSeconds = Math.Max(1, (int)Math.Ceiling(_options.DatabaseCommandTimeout.TotalSeconds));

        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        IServiceProvider sp = scope.ServiceProvider;

        ConsumerTransactionAccessor txAccessor = sp.GetRequiredService<ConsumerTransactionAccessor>();
        ConsumerOutboxContext outboxContext = sp.GetRequiredService<ConsumerOutboxContext>();
        ConsumerPostCommitScheduler? postCommit = sp.GetService<ConsumerPostCommitScheduler>();
        outboxContext.Set(envelope.CorrelationId, envelope.EventId.ToString("D"), traceParent);

        try
        {
            PipelineExecutionOutcome outcome = registration.TransactionMode == ConsumerTransactionMode.EfCore
                ? await ExecuteEfCoreTransactionAsync(
                    registration,
                    sp,
                    txAccessor,
                    envelope,
                    payloadType,
                    typedPayload,
                    retryCount,
                    traceParent,
                    commandTimeoutSeconds,
                    cancellationToken).ConfigureAwait(false)
                : await ExecuteDapperTransactionAsync(
                    registration,
                    sp,
                    txAccessor,
                    envelope,
                    payloadType,
                    typedPayload,
                    retryCount,
                    traceParent,
                    commandTimeoutSeconds,
                    cancellationToken).ConfigureAwait(false);

            if (outcome == PipelineExecutionOutcome.Processed && postCommit is not null)
            {
                await postCommit.FlushAsync(_logger, envelope.EventId, cancellationToken).ConfigureAwait(false);
            }

            return outcome;
        }
        finally
        {
            postCommit?.Clear();
            txAccessor.Detach();
            outboxContext.Clear();

            double txElapsedMs = _timeProvider.GetElapsedTime(txStart).TotalMilliseconds;
            MessagingConsumerTelemetry.TransactionDurationMs.Record(
                txElapsedMs,
                new KeyValuePair<string, object?>("orbit.messaging.module", registration.ConsumerModule),
                new KeyValuePair<string, object?>("orbit.messaging.queue", registration.QueueName),
                new KeyValuePair<string, object?>("orbit.messaging.event_type", envelope.Type));
        }
    }

    private async Task<PipelineExecutionOutcome> ExecuteEfCoreTransactionAsync(
        ConsumerQueueRegistration registration,
        IServiceProvider sp,
        ConsumerTransactionAccessor txAccessor,
        IntegrationEventEnvelope envelope,
        Type payloadType,
        object typedPayload,
        int retryCount,
        string? traceParent,
        int commandTimeoutSeconds,
        CancellationToken cancellationToken)
    {
        var dbContext = (ModuleDbContextBase)sp.GetRequiredService(registration.DbContextType!);
        if (dbContext.Database.CurrentTransaction is not null)
        {
            throw new HandlerTransactionViolationException(
                $"DbContext '{registration.DbContextType!.Name}' already had an open transaction before consumer execution.");
        }

        dbContext.Database.SetCommandTimeout(commandTimeoutSeconds);

        await using IDbContextTransaction efTransaction = await dbContext.Database
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            .ConfigureAwait(false);

        DbConnection dbConnection = dbContext.Database.GetDbConnection();
        DbTransaction dbTransaction = efTransaction.GetDbTransaction();
        txAccessor.Attach(dbConnection, dbTransaction, registration.Schema, commandTimeoutSeconds);

        bool committed = false;
        bool commitAttempted = false;
        try
        {
            InboxIdentityResult inboxResult = await _inboxGate.TryAcquireAsync(
                dbConnection,
                dbTransaction,
                registration.Schema,
                envelope,
                commandTimeoutSeconds,
                cancellationToken).ConfigureAwait(false);

            if (inboxResult.Outcome == InboxAcquireOutcome.Duplicate)
            {
                await efTransaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                return PipelineExecutionOutcome.Duplicate;
            }

            if (inboxResult.Outcome == InboxAcquireOutcome.IdentityCollision)
            {
                throw new EventIdentityCollisionException(inboxResult.MismatchDetails ?? $"EventId '{envelope.EventId}' collided with a different persisted event.");
            }

            if (inboxResult.Outcome == InboxAcquireOutcome.ConflictRowMissing)
            {
                throw new InvalidOperationException(inboxResult.MismatchDetails ?? $"Conflicting inbox row '{envelope.EventId}' disappeared concurrently.");
            }

            RecordHandlerAttempt(registration, envelope.Type);

            int handlerCount;
            try
            {
                handlerCount = await InvokeHandlersAsync(
                    sp,
                    registration.ConsumerModule,
                    envelope,
                    payloadType,
                    typedPayload,
                    retryCount,
                    traceParent,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidOperationException ex) when (IsNestedTransactionConflict(ex))
            {
                throw new HandlerTransactionViolationException(
                    $"Handler attempted to start a nested or independent transaction (e.g. via EfUnitOfWork) inside consumer-owned transaction for event '{envelope.EventId}'.",
                    ex);
            }

            if (handlerCount == 0)
            {
                throw new MissingIntegrationEventHandlerException(
                    $"No IIntegrationEventHandler<{payloadType.Name}> registered for event '{envelope.Type}' v{envelope.Version}.");
            }

            // Fail-closed post-handler transaction integrity detection (EF Core DbContext.Database cannot be hidden at compile time).
            if (!ReferenceEquals(dbContext.Database.CurrentTransaction, efTransaction) || dbTransaction.Connection is null)
            {
                throw new HandlerTransactionViolationException(
                    $"An integration event handler committed, rolled back, disposed, or replaced the consumer-owned EF Core transaction for event '{envelope.EventId}'.");
            }

            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            commitAttempted = true;
            try
            {
                await efTransaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                if (_afterCommitBeforeReturnHookAsync is not null)
                {
                    await _afterCommitBeforeReturnHookAsync(envelope.EventId, cancellationToken).ConfigureAwait(false);
                }

                committed = true;
                return PipelineExecutionOutcome.Processed;
            }
            catch (Exception commitEx) when (commitEx is not OutOfMemoryException and not StackOverflowException)
            {
                throw new AmbiguousCommitOutcomeException(envelope, commitEx);
            }
        }
        finally
        {
            txAccessor.Detach();
            if (!committed && !commitAttempted)
            {
                try
                {
                    await efTransaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // Transaction may already be aborted by PostgreSQL, handler violation, or cancellation.
                }
            }
        }
    }

    private async Task<PipelineExecutionOutcome> ExecuteDapperTransactionAsync(
        ConsumerQueueRegistration registration,
        IServiceProvider sp,
        ConsumerTransactionAccessor txAccessor,
        IntegrationEventEnvelope envelope,
        Type payloadType,
        object typedPayload,
        int retryCount,
        string? traceParent,
        int commandTimeoutSeconds,
        CancellationToken cancellationToken)
    {
        IDbConnectionFactory connectionFactory = registration.ConnectionFactory ?? sp.GetRequiredService<IDbConnectionFactory>();
        await using DbConnection connection = await connectionFactory
            .OpenWriteConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using DbTransaction transaction = await connection
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            .ConfigureAwait(false);

        txAccessor.Attach(connection, transaction, registration.Schema, commandTimeoutSeconds);

        bool committed = false;
        bool commitAttempted = false;
        try
        {
            InboxIdentityResult inboxResult = await _inboxGate.TryAcquireAsync(
                connection,
                transaction,
                registration.Schema,
                envelope,
                commandTimeoutSeconds,
                cancellationToken).ConfigureAwait(false);

            if (inboxResult.Outcome == InboxAcquireOutcome.Duplicate)
            {
                await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                return PipelineExecutionOutcome.Duplicate;
            }

            if (inboxResult.Outcome == InboxAcquireOutcome.IdentityCollision)
            {
                throw new EventIdentityCollisionException(inboxResult.MismatchDetails ?? $"EventId '{envelope.EventId}' collided with a different persisted event.");
            }

            if (inboxResult.Outcome == InboxAcquireOutcome.ConflictRowMissing)
            {
                throw new InvalidOperationException(inboxResult.MismatchDetails ?? $"Conflicting inbox row '{envelope.EventId}' disappeared concurrently.");
            }

            RecordHandlerAttempt(registration, envelope.Type);

            int handlerCount = await InvokeHandlersAsync(
                sp,
                registration.ConsumerModule,
                envelope,
                payloadType,
                typedPayload,
                retryCount,
                traceParent,
                cancellationToken).ConfigureAwait(false);

            if (handlerCount == 0)
            {
                throw new MissingIntegrationEventHandlerException(
                    $"No IIntegrationEventHandler<{payloadType.Name}> registered for event '{envelope.Type}' v{envelope.Version}.");
            }

            if (transaction.Connection is null)
            {
                throw new HandlerTransactionViolationException(
                    $"The consumer-owned Dapper transaction was closed or completed prematurely during event '{envelope.EventId}'.");
            }

            commitAttempted = true;
            try
            {
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                if (_afterCommitBeforeReturnHookAsync is not null)
                {
                    await _afterCommitBeforeReturnHookAsync(envelope.EventId, cancellationToken).ConfigureAwait(false);
                }

                committed = true;
                return PipelineExecutionOutcome.Processed;
            }
            catch (Exception commitEx) when (commitEx is not OutOfMemoryException and not StackOverflowException)
            {
                throw new AmbiguousCommitOutcomeException(envelope, commitEx);
            }
        }
        finally
        {
            txAccessor.Detach();
            if (!committed && !commitAttempted)
            {
                try
                {
                    await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // Transaction may already be aborted by PostgreSQL or cancellation.
                }
            }
        }
    }

    private async Task HandleAmbiguousCommitOutcomeAsync(
        ConsumerQueueRegistration registration,
        IChannel originatingChannel,
        SemaphoreSlim channelAckLock,
        DeliverySnapshot delivery,
        IntegrationEventEnvelope envelope,
        AmbiguousCommitOutcomeException exception,
        CancellationTokenSource queueSuspendCts,
        CancellationToken stoppingToken)
    {
        var moduleTag = new KeyValuePair<string, object?>("orbit.messaging.module", registration.ConsumerModule);
        var queueTag = new KeyValuePair<string, object?>("orbit.messaging.queue", registration.QueueName);
        var eventTypeTag = new KeyValuePair<string, object?>("orbit.messaging.event_type", envelope.Type);

        MessagingConsumerTelemetry.CommitUnknown.Add(1, moduleTag, queueTag, eventTypeTag);
        ConsumerLog.CommitOutcomeUnknown(_logger, exception.InnerException ?? exception, envelope.EventId, registration.QueueName, registration.Schema);

        int commandTimeoutSeconds = Math.Max(1, (int)Math.Ceiling(_options.DatabaseCommandTimeout.TotalSeconds));

        try
        {
            (InboxVerificationOutcome verification, string? mismatchDetails) = await VerifyCommittedOnFreshConnectionAsync(
                registration,
                envelope,
                commandTimeoutSeconds,
                stoppingToken).ConfigureAwait(false);

            if (verification == InboxVerificationOutcome.VerifiedMatch)
            {
                ConsumerLog.CommitOutcomeVerified(_logger, envelope.EventId, registration.QueueName);
                MessagingConsumerTelemetry.MessagesConsumed.Add(
                    1,
                    moduleTag,
                    queueTag,
                    eventTypeTag,
                    new KeyValuePair<string, object?>("orbit.messaging.outcome", "commit_verified"));

                try
                {
                    if (_beforeAckHookAsync is not null)
                    {
                        await _beforeAckHookAsync(originatingChannel, CancellationToken.None).ConfigureAwait(false);
                    }

                    await AckDeliveryAsync(originatingChannel, channelAckLock, delivery.DeliveryTag, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception ackEx)
                {
                    MessagingConsumerTelemetry.AckFailures.Add(
                        1,
                        moduleTag,
                        queueTag,
                        eventTypeTag,
                        new KeyValuePair<string, object?>("orbit.messaging.ack_phase", "post_commit_verified"));
                    ConsumerLog.AckFailedAfterCommit(_logger, ackEx, envelope.EventId, registration.QueueName);
                }

                return;
            }

            if (verification == InboxVerificationOutcome.IdentityCollision)
            {
                var collisionEx = new EventIdentityCollisionException(
                    mismatchDetails ?? $"EventId '{envelope.EventId}' matched an incompatible persisted record during commit verification.");
                MessagingConsumerTelemetry.IdentityCollisions.Add(1, moduleTag, queueTag, eventTypeTag);
                await HandleCriticalInfrastructureFailureAsync(
                    registration,
                    originatingChannel,
                    channelAckLock,
                    delivery,
                    ConsumerFailureReasons.EventIdentityCollision,
                    envelope.Type,
                    envelope.EventId.ToString("D"),
                    collisionEx,
                    queueSuspendCts,
                    CancellationToken.None).ConfigureAwait(false);
                return;
            }

            // Row NOT found on fresh connection -> commit rolled back on server.
            // Do NOT acknowledge and do NOT consume normal business retry budget; requeue after bounded backoff.
            ConsumerLog.CommitOutcomeUnverifiedRequeue(_logger, null, envelope.EventId, registration.QueueName, "inbox_row_not_found");
        }
        catch (Exception verifyEx) when (verifyEx is not OutOfMemoryException and not StackOverflowException)
        {
            // Fresh DB verification failed (e.g. DB still unreachable).
            // Never acknowledge an unverified commit and never consume business retry budget.
            ConsumerLog.CommitOutcomeUnverifiedRequeue(_logger, verifyEx, envelope.EventId, registration.QueueName, verifyEx.GetType().Name);
        }

        try
        {
            await Task.Delay(_options.RecoveryInitialBackoff, _timeProvider, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Proceeding to best-effort requeue.
        }

        await TryNackRequeueAsync(originatingChannel, channelAckLock, delivery.DeliveryTag, CancellationToken.None).ConfigureAwait(false);
    }

    private async Task<(InboxVerificationOutcome Outcome, string? MismatchDetails)> VerifyCommittedOnFreshConnectionAsync(
        ConsumerQueueRegistration registration,
        IntegrationEventEnvelope envelope,
        int commandTimeoutSeconds,
        CancellationToken cancellationToken)
    {
        using var verifyCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        verifyCts.CancelAfter(_options.DatabaseCommandTimeout);

        await using AsyncServiceScope freshScope = _scopeFactory.CreateAsyncScope();
        IServiceProvider sp = freshScope.ServiceProvider;

        if (registration.TransactionMode == ConsumerTransactionMode.EfCore)
        {
            var freshDbContext = (ModuleDbContextBase)sp.GetRequiredService(registration.DbContextType!);
            DbConnection conn = freshDbContext.Database.GetDbConnection();
            if (conn.State != ConnectionState.Open)
            {
                await conn.OpenAsync(verifyCts.Token).ConfigureAwait(false);
            }

            return await TransactionalInboxGate.VerifyCommittedRecordAsync(
                conn,
                registration.Schema,
                envelope,
                commandTimeoutSeconds,
                verifyCts.Token).ConfigureAwait(false);
        }

        IDbConnectionFactory factory = registration.ConnectionFactory ?? sp.GetRequiredService<IDbConnectionFactory>();
        await using DbConnection freshConn = await factory.OpenWriteConnectionAsync(verifyCts.Token).ConfigureAwait(false);
        return await TransactionalInboxGate.VerifyCommittedRecordAsync(
            freshConn,
            registration.Schema,
            envelope,
            commandTimeoutSeconds,
            verifyCts.Token).ConfigureAwait(false);
    }

    private async Task HandleCriticalInfrastructureFailureAsync(
        ConsumerQueueRegistration registration,
        IChannel originatingChannel,
        SemaphoreSlim channelAckLock,
        DeliverySnapshot delivery,
        string reasonCode,
        string resolvedEventType,
        string resolvedEventIdText,
        Exception exception,
        CancellationTokenSource queueSuspendCts,
        CancellationToken cancellationToken)
    {
        var moduleTag = new KeyValuePair<string, object?>("orbit.messaging.module", registration.ConsumerModule);
        var queueTag = new KeyValuePair<string, object?>("orbit.messaging.queue", registration.QueueName);
        var eventTypeTag = new KeyValuePair<string, object?>("orbit.messaging.event_type", resolvedEventType);

        MessagingConsumerTelemetry.InfrastructureFailures.Add(
            1,
            moduleTag,
            queueTag,
            eventTypeTag,
            new KeyValuePair<string, object?>("orbit.messaging.reason", reasonCode));

        MessagingConsumerTelemetry.MessagesFailed.Add(
            1,
            moduleTag,
            queueTag,
            eventTypeTag,
            new KeyValuePair<string, object?>("orbit.messaging.category", "infrastructure"));

        ConsumerLog.CriticalInfrastructureFailureSuspendingQueue(
            _logger,
            exception,
            reasonCode,
            registration.QueueName,
            resolvedEventIdText,
            exception.Message);

        // Suspend affected queue consumer FIRST so ReceivedAsync and ProcessDeliveryGuardedAsync
        // immediately reject any redelivered message before we requeue this delivery back to the broker.
        await queueSuspendCts.CancelAsync().ConfigureAwait(false);

        // Preserve valid business message in queue (NEVER drain into DLQ!).
        await TryNackRequeueAsync(originatingChannel, channelAckLock, delivery.DeliveryTag, cancellationToken).ConfigureAwait(false);

        _faultedQueues[registration.QueueName] = reasonCode;
    }

    private async Task HandleRetryableFailureAsync(
        ConsumerQueueRegistration registration,
        IChannel originatingChannel,
        SemaphoreSlim channelAckLock,
        IReadOnlyList<RetryQueueStage> retryStages,
        DeliverySnapshot delivery,
        int retryCount,
        string resolvedEventType,
        string resolvedEventIdText,
        string? traceParent,
        Exception failure,
        CancellationToken stoppingToken)
    {
        string targetDescription = retryCount < retryStages.Count
            ? $"{registration.QueueName}{retryStages[retryCount].Suffix}"
            : $"{registration.QueueName}.dlq";

        try
        {
            if (retryCount < retryStages.Count)
            {
                RetryQueueStage stage = retryStages[retryCount];
                int nextRetryCount = retryCount + 1;

                await _retryRouter.RouteToRetryStageAsync(
                    registration,
                    delivery,
                    stage,
                    nextRetryCount,
                    resolvedEventType,
                    traceParent,
                    failure,
                    stoppingToken).ConfigureAwait(false);

                ConsumerLog.RoutedToRetry(_logger, failure, resolvedEventIdText, resolvedEventType, registration.QueueName, stage.Suffix, nextRetryCount);
            }
            else
            {
                await _retryRouter.RouteToDeadLetterAsync(
                    registration,
                    delivery,
                    retryCount,
                    ConsumerFailureReasons.RetriesExhausted,
                    resolvedEventType,
                    traceParent,
                    failure,
                    stoppingToken).ConfigureAwait(false);

                ConsumerLog.RoutedToDlq(_logger, failure, resolvedEventIdText, resolvedEventType, registration.QueueName, ConsumerFailureReasons.RetriesExhausted, retryCount);
            }
        }
        catch (Exception transferEx) when (transferEx is not OutOfMemoryException and not StackOverflowException)
        {
            // Transfer failed: do NOT ack original delivery! Apply bounded backoff (no DB locks held) then requeue.
            TimeSpan backoff = _options.RecoveryInitialBackoff;
            ConsumerLog.TransferPublishFailed(_logger, transferEx, registration.QueueName, targetDescription, backoff.TotalMilliseconds);

            try
            {
                await Task.Delay(backoff, _timeProvider, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Proceeding to best-effort requeue during shutdown.
            }

            await TryNackRequeueAsync(originatingChannel, channelAckLock, delivery.DeliveryTag, CancellationToken.None).ConfigureAwait(false);
            return;
        }

        // Original delivery is ACKed strictly on originatingChannel ONLY AFTER retry/DLQ broker confirm succeeds!
        try
        {
            if (_beforeAckHookAsync is not null)
            {
                await _beforeAckHookAsync(originatingChannel, CancellationToken.None).ConfigureAwait(false);
            }

            await AckDeliveryAsync(originatingChannel, channelAckLock, delivery.DeliveryTag, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ackEx)
        {
            MessagingConsumerTelemetry.AckFailures.Add(
                1,
                new KeyValuePair<string, object?>("orbit.messaging.module", registration.ConsumerModule),
                new KeyValuePair<string, object?>("orbit.messaging.queue", registration.QueueName),
                new KeyValuePair<string, object?>("orbit.messaging.event_type", resolvedEventType),
                new KeyValuePair<string, object?>("orbit.messaging.ack_phase", "post_transfer"));
            ConsumerLog.AckFailedAfterConfirmedTransfer(_logger, ackEx, targetDescription, resolvedEventIdText, registration.QueueName);
        }
    }

    private async Task DeadLetterPoisonAsync(
        ConsumerQueueRegistration registration,
        IChannel originatingChannel,
        SemaphoreSlim channelAckLock,
        DeliverySnapshot delivery,
        int retryCount,
        string reasonCode,
        string resolvedEventType,
        string resolvedEventIdText,
        string? traceParent,
        Exception? failure,
        CancellationToken stoppingToken)
    {
        MessagingConsumerTelemetry.MessagesFailed.Add(
            1,
            new KeyValuePair<string, object?>("orbit.messaging.module", registration.ConsumerModule),
            new KeyValuePair<string, object?>("orbit.messaging.queue", registration.QueueName),
            new KeyValuePair<string, object?>("orbit.messaging.event_type", resolvedEventType),
            new KeyValuePair<string, object?>("orbit.messaging.category", "poison"));

        string targetDescription = $"{registration.QueueName}.dlq";
        try
        {
            await _retryRouter.RouteToDeadLetterAsync(
                registration,
                delivery,
                retryCount,
                reasonCode,
                resolvedEventType,
                traceParent,
                failure,
                stoppingToken).ConfigureAwait(false);

            ConsumerLog.RoutedToDlq(_logger, failure, resolvedEventIdText, resolvedEventType, registration.QueueName, reasonCode, retryCount);
        }
        catch (Exception transferEx) when (transferEx is not OutOfMemoryException and not StackOverflowException)
        {
            TimeSpan backoff = _options.RecoveryInitialBackoff;
            ConsumerLog.TransferPublishFailed(_logger, transferEx, registration.QueueName, targetDescription, backoff.TotalMilliseconds);

            try
            {
                await Task.Delay(backoff, _timeProvider, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Proceeding to best-effort requeue.
            }

            await TryNackRequeueAsync(originatingChannel, channelAckLock, delivery.DeliveryTag, CancellationToken.None).ConfigureAwait(false);
            return;
        }

        try
        {
            if (_beforeAckHookAsync is not null)
            {
                await _beforeAckHookAsync(originatingChannel, CancellationToken.None).ConfigureAwait(false);
            }

            await AckDeliveryAsync(originatingChannel, channelAckLock, delivery.DeliveryTag, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ackEx)
        {
            MessagingConsumerTelemetry.AckFailures.Add(
                1,
                new KeyValuePair<string, object?>("orbit.messaging.module", registration.ConsumerModule),
                new KeyValuePair<string, object?>("orbit.messaging.queue", registration.QueueName),
                new KeyValuePair<string, object?>("orbit.messaging.event_type", resolvedEventType),
                new KeyValuePair<string, object?>("orbit.messaging.ack_phase", "post_dlq_transfer"));
            ConsumerLog.AckFailedAfterConfirmedTransfer(_logger, ackEx, targetDescription, resolvedEventIdText, registration.QueueName);
        }
    }

    private Task<int> InvokeHandlersAsync(
        IServiceProvider sp,
        string consumerModule,
        IntegrationEventEnvelope envelope,
        Type payloadType,
        object typedPayload,
        int retryCount,
        string? traceParent,
        CancellationToken cancellationToken)
    {
        Func<IServiceProvider, string, IntegrationEventEnvelope, object, int, string?, CancellationToken, Task<int>> invoker =
            _dispatcherCache.GetOrAdd(payloadType, static type =>
            {
                MethodInfo closed = DispatchTypedMethod.MakeGenericMethod(type);
                return closed.CreateDelegate<Func<IServiceProvider, string, IntegrationEventEnvelope, object, int, string?, CancellationToken, Task<int>>>();
            });

        return invoker(sp, consumerModule, envelope, typedPayload, retryCount, traceParent, cancellationToken);
    }

    internal static async Task<int> DispatchHandlersForModuleAsync<TEvent>(
        IServiceProvider sp,
        string consumerModule,
        IntegrationEventEnvelope envelope,
        object payloadObj,
        int retryCount,
        string? traceParent,
        CancellationToken cancellationToken)
        where TEvent : class
    {
        IIntegrationEventHandler<TEvent>[] handlers =
        [
            .. sp.GetServices<IIntegrationEventHandler<TEvent>>()
                .Where(h => IsHandlerOwnedByModule(h.GetType(), consumerModule)),
        ];
        if (handlers.Length == 0)
        {
            return 0;
        }

        var context = new ConsumeContext<TEvent>(
            Message: (TEvent)payloadObj,
            EventId: envelope.EventId,
            EventType: envelope.Type,
            Version: envelope.Version,
            OccurredAt: envelope.OccurredAt,
            AggregateId: envelope.AggregateId,
            AggregateVersion: envelope.AggregateVersion,
            CorrelationId: envelope.CorrelationId,
            CausationId: envelope.CausationId,
            TraceParent: traceParent,
            Attempt: retryCount + 1,
            RetryCount: retryCount);

        foreach (IIntegrationEventHandler<TEvent> handler in handlers)
        {
            await handler.HandleAsync(context, cancellationToken).ConfigureAwait(false);
        }

        return handlers.Length;
    }

    internal static bool IsHandlerOwnedByModule(Type handlerType, string consumerModule)
    {
        const string ModulePrefix = "Orbit.Modules.";

        // In a modular monolith all modules share one DI container, so each queue must dispatch
        // only handlers owned by its ConsumerModule (whose transaction and inbox table it holds).
        string? candidate = null;
        string? assemblyName = handlerType.Assembly.GetName().Name;
        if (assemblyName is not null && assemblyName.StartsWith(ModulePrefix, StringComparison.OrdinalIgnoreCase))
        {
            candidate = assemblyName;
        }
        else if (handlerType.Namespace is { } ns && ns.StartsWith(ModulePrefix, StringComparison.OrdinalIgnoreCase))
        {
            candidate = ns;
        }

        if (candidate is null)
        {
            return true;
        }

        string rest = candidate[ModulePrefix.Length..];
        int dotIndex = rest.IndexOf('.', StringComparison.Ordinal);
        string ownerModule = dotIndex >= 0 ? rest[..dotIndex] : rest;
        return string.Equals(ownerModule, consumerModule, StringComparison.OrdinalIgnoreCase);
    }

    private static void RecordHandlerAttempt(ConsumerQueueRegistration registration, string eventType)
    {
        MessagingConsumerTelemetry.HandlerAttempts.Add(
            1,
            new KeyValuePair<string, object?>("orbit.messaging.module", registration.ConsumerModule),
            new KeyValuePair<string, object?>("orbit.messaging.queue", registration.QueueName),
            new KeyValuePair<string, object?>("orbit.messaging.event_type", eventType));
    }

    private static bool IsNestedTransactionConflict(InvalidOperationException exception) =>
        exception.Message.Contains("already in a transaction", StringComparison.OrdinalIgnoreCase)
        || exception.Message.Contains("already started a transaction", StringComparison.OrdinalIgnoreCase)
        || exception.Message.Contains("parallel transactions are not supported", StringComparison.OrdinalIgnoreCase);

    private static async Task AckDeliveryAsync(
        IChannel originatingChannel,
        SemaphoreSlim ackLock,
        ulong deliveryTag,
        CancellationToken cancellationToken)
    {
        await ackLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!originatingChannel.IsOpen)
            {
                throw new AlreadyClosedException(new ShutdownEventArgs(ShutdownInitiator.Library, 0, "Originating consumer channel is closed."));
            }

            await originatingChannel.BasicAckAsync(deliveryTag, multiple: false, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ackLock.Release();
        }
    }

    private static async Task TryNackRequeueAsync(
        IChannel originatingChannel,
        SemaphoreSlim ackLock,
        ulong deliveryTag,
        CancellationToken cancellationToken)
    {
        try
        {
            await ackLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (originatingChannel.IsOpen)
                {
                    await originatingChannel.BasicNackAsync(deliveryTag, multiple: false, requeue: true, cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                ackLock.Release();
            }
        }
        catch (Exception)
        {
            // Channel closed; RabbitMQ automatically redelivers unacknowledged deliveries.
        }
    }

    private static async Task WaitForCancellationOrSignalAsync(Task signalTask, CancellationToken cancellationToken)
    {
        var cancelTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using CancellationTokenRegistration reg = cancellationToken.Register(static state =>
            ((TaskCompletionSource)state!).TrySetResult(), cancelTcs);

        await Task.WhenAny(signalTask, cancelTcs.Task).ConfigureAwait(false);
    }

    private static DeliverySnapshot CaptureSnapshot(BasicDeliverEventArgs args)
    {
        byte[] bodyCopy = args.Body.ToArray();
        Dictionary<string, object?> headersCopy = new(StringComparer.Ordinal);
        if (args.BasicProperties.Headers is not null)
        {
            foreach ((string key, object? value) in args.BasicProperties.Headers)
            {
                headersCopy[key] = value is byte[] bytes ? bytes.ToArray() : value;
            }
        }

        return new DeliverySnapshot(
            DeliveryTag: args.DeliveryTag,
            RoutingKey: args.RoutingKey,
            Body: bodyCopy,
            MessageId: args.BasicProperties.MessageId,
            Type: args.BasicProperties.Type,
            CorrelationId: args.BasicProperties.CorrelationId,
            ContentType: args.BasicProperties.ContentType,
            ContentEncoding: args.BasicProperties.ContentEncoding,
            Timestamp: args.BasicProperties.Timestamp,
            Headers: headersCopy);
    }

    private static Activity? StartConsumerActivity(
        ConsumerQueueRegistration registration,
        DeliverySnapshot delivery,
        string? traceParent,
        IntegrationEventEnvelope? envelope)
    {
        bool hasParent = !string.IsNullOrWhiteSpace(traceParent)
            && ActivityContext.TryParse(traceParent.Trim(), traceState: null, isRemote: true, out ActivityContext parentContext);

        Activity? activity = hasParent
            ? MessagingTelemetry.ActivitySource.StartActivity("messaging.consume", ActivityKind.Consumer, parentContext)
            : MessagingTelemetry.ActivitySource.StartActivity("messaging.consume", ActivityKind.Consumer);

        if (activity is null)
        {
            return null;
        }

        activity.SetTag("messaging.system", "rabbitmq");
        activity.SetTag("messaging.destination.name", registration.QueueName);
        activity.SetTag("messaging.rabbitmq.destination.routing_key", delivery.RoutingKey);
        activity.SetTag("orbit.messaging.module", registration.ConsumerModule);
        activity.SetTag("orbit.db.schema", registration.Schema);

        if (envelope is not null)
        {
            EnrichActivityWithEnvelope(activity, envelope, attempt: null);
        }
        else if (!string.IsNullOrWhiteSpace(delivery.MessageId))
        {
            activity.SetTag("messaging.message.id", delivery.MessageId);
        }

        return activity;
    }

    private static void EnrichActivityWithEnvelope(Activity? activity, IntegrationEventEnvelope envelope, int? attempt)
    {
        if (activity is null)
        {
            return;
        }

        activity.SetTag("messaging.message.id", envelope.EventId.ToString("D"));
        activity.SetTag("orbit.messaging.event_type", envelope.Type);
        activity.SetTag("orbit.messaging.event_version", envelope.Version);
        if (attempt.HasValue)
        {
            activity.SetTag("orbit.messaging.attempt", attempt.Value);
        }
    }

    private static void ValidateEnvelopeFields(IntegrationEventEnvelope envelope)
    {
        if (envelope.EventId == Guid.Empty)
        {
            throw new ArgumentException("Envelope EventId cannot be empty.");
        }

        if (string.IsNullOrWhiteSpace(envelope.Type))
        {
            throw new ArgumentException("Envelope Type cannot be empty.");
        }

        if (envelope.Version < 1)
        {
            throw new ArgumentException("Envelope Version must be >= 1.");
        }

        if (string.IsNullOrWhiteSpace(envelope.AggregateId))
        {
            throw new ArgumentException("Envelope AggregateId cannot be empty.");
        }

        if (envelope.AggregateVersion < 0)
        {
            throw new ArgumentException("Envelope AggregateVersion cannot be negative.");
        }

        if (string.IsNullOrWhiteSpace(envelope.Payload))
        {
            throw new ArgumentException("Envelope Payload cannot be empty.");
        }
    }

    private TimeSpan ComputeBackoff(int consecutiveFailures)
    {
        double exponent = Math.Min(consecutiveFailures - 1, 10);
        double scaledMs = _options.RecoveryInitialBackoff.TotalMilliseconds * Math.Pow(2, exponent);
        double boundedMs = Math.Min(scaledMs, _options.RecoveryMaxBackoff.TotalMilliseconds);
        return TimeSpan.FromMilliseconds(boundedMs);
    }

    private enum PipelineExecutionOutcome
    {
        Processed = 0,
        Duplicate = 1
    }

    private sealed class MissingIntegrationEventHandlerException(string message) : Exception(message);

    private sealed class HandlerTransactionViolationException(string message, Exception? innerException = null)
        : Exception(message, innerException);

    private sealed class EventIdentityCollisionException(string message) : Exception(message);

    private sealed class AmbiguousCommitOutcomeException(IntegrationEventEnvelope envelope, Exception innerException)
        : Exception($"Ambiguous PostgreSQL commit outcome for event '{envelope.EventId}'.", innerException);
}
