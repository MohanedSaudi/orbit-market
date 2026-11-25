using System.Collections.Concurrent;
using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;

using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;

namespace Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;

/// <summary>
/// In-house <see cref="IPublishEndpoint"/> backed by <c>RabbitMQ.Client</c> v7 async channels
/// with publisher confirmations, bounded confirm timeouts, exclusive channel leasing, and W3C trace propagation.
/// </summary>
public sealed class RabbitMqEventPublisher : IPublishEndpoint, IAsyncDisposable
{
    private readonly IRabbitMqConnectionProvider _connectionProvider;
    private readonly RabbitMqOptions _options;
    private readonly IRoutingKeyResolver _routingKeyResolver;
    private readonly IIntegrationEventEnvelopeSerializer _serializer;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<RabbitMqEventPublisher> _logger;
    private readonly SemaphoreSlim _channelSlots;
    private readonly ConcurrentBag<PooledConfirmChannel> _channelPool = [];
    private int _disposed;

    public RabbitMqEventPublisher(
        IRabbitMqConnectionProvider connectionProvider,
        RabbitMqOptions options,
        IRoutingKeyResolver routingKeyResolver,
        IIntegrationEventEnvelopeSerializer serializer,
        TimeProvider timeProvider,
        ILogger<RabbitMqEventPublisher> logger)
    {
        ArgumentNullException.ThrowIfNull(connectionProvider);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(routingKeyResolver);
        ArgumentNullException.ThrowIfNull(serializer);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);
        options.Validate();

        _connectionProvider = connectionProvider;
        _options = options;
        _routingKeyResolver = routingKeyResolver;
        _serializer = serializer;
        _timeProvider = timeProvider;
        _logger = logger;
        _channelSlots = new SemaphoreSlim(_options.MaxChannelPoolSize, _options.MaxChannelPoolSize);
    }

    public Task PublishAsync<TMessage>(
        TMessage message,
        PublishContext context,
        CancellationToken cancellationToken)
        where TMessage : class
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(context);

        string payload = _serializer.SerializePayload(message);
        string eventType = string.IsNullOrWhiteSpace(context.EventType)
            ? message.GetType().FullName ?? message.GetType().Name
            : context.EventType;

        string? traceParent = TraceContextResolver.ResolveOutgoingTraceParent(
            startedActivity: null,
            envelopeTraceParent: context.TraceParent);

        IntegrationEventEnvelope envelope = IntegrationEventEnvelope.Create(
            eventId: context.EventId ?? Guid.CreateVersion7(),
            type: eventType,
            version: context.Version,
            occurredAt: context.OccurredAt ?? _timeProvider.GetUtcNow(),
            correlationId: context.CorrelationId,
            causationId: context.CausationId,
            traceParent: traceParent,
            aggregateId: context.AggregateId,
            aggregateVersion: context.AggregateVersion,
            payload: payload);

        return PublishEnvelopeAsync(envelope, context.Module, context.RoutingKey, cancellationToken);
    }

    public async Task PublishEnvelopeAsync(
        IntegrationEventEnvelope envelope,
        string moduleName,
        string? routingKey = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentNullException.ThrowIfNull(envelope);

        string normalizedModule = MessagingIdentifiers.ValidateModuleName(moduleName);
        string exchange = _routingKeyResolver.ResolveExchange(normalizedModule);
        string resolvedRoutingKey = _routingKeyResolver.ResolveRoutingKey(normalizedModule, envelope, routingKey);

        bool hasParent = TraceContextResolver.TryResolveParentContext(envelope.TraceParent, out ActivityContext parentContext);
        using Activity? activity = hasParent
            ? MessagingTelemetry.ActivitySource.StartActivity("messaging.publish", ActivityKind.Producer, parentContext)
            : MessagingTelemetry.ActivitySource.StartActivity("messaging.publish", ActivityKind.Producer);

        activity?.SetTag("messaging.system", "rabbitmq");
        activity?.SetTag("messaging.destination.name", exchange);
        activity?.SetTag("messaging.rabbitmq.destination.routing_key", resolvedRoutingKey);
        activity?.SetTag("messaging.message.id", envelope.EventId.ToString("D"));
        activity?.SetTag("orbit.messaging.module", normalizedModule);
        activity?.SetTag("orbit.messaging.event_type", envelope.Type);
        activity?.SetTag("orbit.messaging.event_version", envelope.Version);

        string? outgoingTraceParent = TraceContextResolver.ResolveOutgoingTraceParent(activity, envelope.TraceParent);
        ReadOnlyMemory<byte> body = _serializer.SerializeEnvelope(envelope);
        BasicProperties properties = BuildBasicProperties(envelope, outgoingTraceParent);

        long startTimestamp = _timeProvider.GetTimestamp();
        PooledConfirmChannel? leased = null;
        bool returnToPool = false;

        await _channelSlots.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            leased = await RentChannelAsync(cancellationToken).ConfigureAwait(false);
            leased.ResetReturnCapture(properties.MessageId!);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(_options.PublishConfirmTimeout);

            try
            {
                await leased.Channel.BasicPublishAsync(
                    exchange: exchange,
                    routingKey: resolvedRoutingKey,
                    mandatory: _options.Mandatory,
                    basicProperties: properties,
                    body: body,
                    cancellationToken: timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                activity?.SetStatus(ActivityStatusCode.Error, "Cancelled");
                throw;
            }
            catch (OperationCanceledException ex)
            {
                var timeoutException = new PublishConfirmTimeoutException(_options.PublishConfirmTimeout, ex);
                RecordFailure(activity, normalizedModule, envelope, "confirm_timeout", timeoutException, startTimestamp);
                throw timeoutException;
            }
            catch (PublishReturnException ex)
            {
                returnToPool = leased.Channel.IsOpen;
                _ = leased.ConsumeReturnedArgs();
                var unroutable = new UnroutableMessageException(
                    string.IsNullOrWhiteSpace(ex.Exchange) ? exchange : ex.Exchange,
                    string.IsNullOrWhiteSpace(ex.RoutingKey) ? resolvedRoutingKey : ex.RoutingKey,
                    string.IsNullOrWhiteSpace(ex.ReplyText) ? ex.Message : ex.ReplyText);
                RecordFailure(activity, normalizedModule, envelope, "unroutable", unroutable, startTimestamp);
                throw unroutable;
            }
            catch (PublishException ex) when (ex.IsReturn)
            {
                returnToPool = leased.Channel.IsOpen;
                BasicReturnEventArgs? returnedArgs = leased.ConsumeReturnedArgs();
                var unroutable = new UnroutableMessageException(exchange, resolvedRoutingKey, returnedArgs?.ReplyText ?? ex.Message);
                RecordFailure(activity, normalizedModule, envelope, "unroutable", unroutable, startTimestamp);
                throw unroutable;
            }
            catch (PublishException ex)
            {
                returnToPool = leased.Channel.IsOpen;
                var nackException = new BrokerNackException($"RabbitMQ NACKed event '{envelope.EventId}'.", ex);
                RecordFailure(activity, normalizedModule, envelope, "broker_nack", nackException, startTimestamp);
                throw nackException;
            }
            catch (Exception ex) when (ex is BrokerUnreachableException or AlreadyClosedException or OperationInterruptedException or IOException or TimeoutException)
            {
                var unavailable = new BrokerUnavailableException($"RabbitMQ connection/channel failed while publishing event '{envelope.EventId}'.", ex);
                RecordFailure(activity, normalizedModule, envelope, "broker_unavailable", unavailable, startTimestamp);
                throw unavailable;
            }

            returnToPool = leased.Channel.IsOpen;

            if (_options.Mandatory && leased.ConsumeReturnedArgs() is { } returned)
            {
                var unroutable = new UnroutableMessageException(exchange, resolvedRoutingKey, returned.ReplyText);
                RecordFailure(activity, normalizedModule, envelope, "unroutable", unroutable, startTimestamp);
                throw unroutable;
            }

            RecordSuccess(normalizedModule, exchange, envelope, startTimestamp);
        }
        finally
        {
            if (leased is not null)
            {
                if (returnToPool && Volatile.Read(ref _disposed) == 0)
                {
                    _channelPool.Add(leased);
                }
                else
                {
                    await leased.DisposeAsync().ConfigureAwait(false);
                }
            }

            _channelSlots.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        while (_channelPool.TryTake(out PooledConfirmChannel? pooled))
        {
            await pooled.DisposeAsync().ConfigureAwait(false);
        }

        _channelSlots.Dispose();
    }

    private async ValueTask<PooledConfirmChannel> RentChannelAsync(CancellationToken cancellationToken)
    {
        while (_channelPool.TryTake(out PooledConfirmChannel? pooled))
        {
            if (pooled.Channel.IsOpen)
            {
                return pooled;
            }

            await pooled.DisposeAsync().ConfigureAwait(false);
        }

        IChannel channel = await _connectionProvider.CreatePublishChannelAsync(cancellationToken).ConfigureAwait(false);
        return new PooledConfirmChannel(channel);
    }

    private static BasicProperties BuildBasicProperties(
        IntegrationEventEnvelope envelope,
        string? outgoingTraceParent)
    {
        string eventIdText = envelope.EventId.ToString("D");
        var headers = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["event_id"] = eventIdText,
            ["type"] = envelope.Type,
            ["version"] = envelope.Version,
            ["aggregate_id"] = envelope.AggregateId,
            ["aggregate_version"] = envelope.AggregateVersion,
            ["occurred_at"] = envelope.OccurredAt.ToString("O")
        };

        if (!string.IsNullOrWhiteSpace(envelope.CorrelationId))
        {
            headers["correlation_id"] = envelope.CorrelationId;
        }

        if (!string.IsNullOrWhiteSpace(envelope.CausationId))
        {
            headers["causation_id"] = envelope.CausationId;
        }

        if (!string.IsNullOrWhiteSpace(outgoingTraceParent))
        {
            headers["traceparent"] = outgoingTraceParent;
        }

        return new BasicProperties
        {
            DeliveryMode = DeliveryModes.Persistent,
            ContentType = "application/json",
            ContentEncoding = "utf-8",
            MessageId = eventIdText,
            Type = envelope.Type,
            CorrelationId = envelope.CorrelationId,
            Timestamp = new AmqpTimestamp(envelope.OccurredAt.ToUnixTimeSeconds()),
            Headers = headers
        };
    }

    private void RecordSuccess(
        string module,
        string exchange,
        IntegrationEventEnvelope envelope,
        long startTimestamp)
    {
        double elapsedMs = _timeProvider.GetElapsedTime(startTimestamp).TotalMilliseconds;
        var moduleTag = new KeyValuePair<string, object?>("orbit.messaging.module", module);

        MessagingTelemetry.MessagesPublished.Add(1, moduleTag);
        MessagingTelemetry.PublishDurationMs.Record(elapsedMs, moduleTag);
        MessagingLog.MessageConfirmed(_logger, envelope.EventId, envelope.Type, module, exchange);
    }

    private void RecordFailure(
        Activity? activity,
        string module,
        IntegrationEventEnvelope envelope,
        string failureKind,
        Exception exception,
        long startTimestamp)
    {
        double elapsedMs = _timeProvider.GetElapsedTime(startTimestamp).TotalMilliseconds;
        var moduleTag = new KeyValuePair<string, object?>("orbit.messaging.module", module);
        var failureTag = new KeyValuePair<string, object?>("orbit.messaging.failure_kind", failureKind);

        activity?.SetStatus(ActivityStatusCode.Error, failureKind);
        MessagingTelemetry.MessagesPublishFailed.Add(1, moduleTag, failureTag);
        MessagingTelemetry.PublishDurationMs.Record(elapsedMs, moduleTag, failureTag);
        MessagingLog.MessagePublishFailed(_logger, exception, envelope.EventId, envelope.Type, module, failureKind);
    }

    private sealed class PooledConfirmChannel : IAsyncDisposable
    {
        private readonly AsyncEventHandler<BasicReturnEventArgs> _returnHandler;
        private string? _expectedMessageId;
        private BasicReturnEventArgs? _returnedArgs;

        public PooledConfirmChannel(IChannel channel)
        {
            Channel = channel;
            _returnHandler = (_, args) =>
            {
                string? expected = Volatile.Read(ref _expectedMessageId);
                if (expected is null || string.Equals(args.BasicProperties.MessageId, expected, StringComparison.Ordinal))
                {
                    Volatile.Write(ref _returnedArgs, args);
                }

                return Task.CompletedTask;
            };
            Channel.BasicReturnAsync += _returnHandler;
        }

        public IChannel Channel { get; }

        public void ResetReturnCapture(string messageId)
        {
            Volatile.Write(ref _expectedMessageId, messageId);
            Volatile.Write(ref _returnedArgs, null);
        }

        public BasicReturnEventArgs? ConsumeReturnedArgs() =>
            Interlocked.Exchange(ref _returnedArgs, null);

        public async ValueTask DisposeAsync()
        {
            Channel.BasicReturnAsync -= _returnHandler;
            await Channel.DisposeAsync().ConfigureAwait(false);
        }
    }
}
