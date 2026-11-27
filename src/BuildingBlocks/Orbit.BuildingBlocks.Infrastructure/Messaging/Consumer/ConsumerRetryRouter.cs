using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;

using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;

namespace Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;

/// <summary>Immutable snapshot of an incoming RabbitMQ delivery captured synchronously before callback return.</summary>
internal sealed record DeliverySnapshot(
    ulong DeliveryTag,
    string RoutingKey,
    byte[] Body,
    string? MessageId,
    string? Type,
    string? CorrelationId,
    string? ContentType,
    string? ContentEncoding,
    AmqpTimestamp Timestamp,
    Dictionary<string, object?> Headers);

/// <summary>
/// Routes failed or poison consumer deliveries to retry TTL queues or <c>orbit.dlx</c> using dedicated,
/// exclusively leased confirmed publish channels with <c>mandatory: true</c> forced independently of general
/// publisher settings.
/// </summary>
internal sealed class ConsumerRetryRouter : IAsyncDisposable
{
    private readonly IRabbitMqConnectionProvider _connectionProvider;
    private readonly RabbitMqOptions _rabbitMqOptions;
    private readonly RabbitMqConsumerOptions _consumerOptions;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _channelSlots;
    private readonly ConcurrentBag<PooledTransferChannel> _channelPool = [];
    private int _disposed;

    public ConsumerRetryRouter(
        IRabbitMqConnectionProvider connectionProvider,
        RabbitMqOptions rabbitMqOptions,
        RabbitMqConsumerOptions consumerOptions,
        TimeProvider timeProvider)
    {
        _connectionProvider = connectionProvider;
        _rabbitMqOptions = rabbitMqOptions;
        _consumerOptions = consumerOptions;
        _timeProvider = timeProvider;
        int poolSize = Math.Clamp(rabbitMqOptions.MaxChannelPoolSize, 1, 64);
        _channelSlots = new SemaphoreSlim(poolSize, poolSize);
    }

    public static bool TryParseRetryCount(
        IDictionary<string, object?>? headers,
        int maxRetries,
        out int retryCount)
    {
        retryCount = 0;
        if (headers is null || !headers.TryGetValue(ConsumerHeaderNames.RetryCount, out object? raw) || raw is null)
        {
            return true;
        }

        long parsed;
        switch (raw)
        {
            case sbyte sb:
                parsed = sb;
                break;
            case byte b:
                parsed = b;
                break;
            case short s:
                parsed = s;
                break;
            case ushort us:
                parsed = us;
                break;
            case int i:
                parsed = i;
                break;
            case uint ui:
                parsed = ui;
                break;
            case long l:
                parsed = l;
                break;
            case string str:
                if (!long.TryParse(str.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                {
                    return false;
                }

                break;
            case byte[] bytes:
                string text = Encoding.UTF8.GetString(bytes).Trim();
                if (!long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                {
                    return false;
                }

                break;
            case ReadOnlyMemory<byte> mem:
                string memText = Encoding.UTF8.GetString(mem.Span).Trim();
                if (!long.TryParse(memText, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                {
                    return false;
                }

                break;
            default:
                return false;
        }

        if (parsed < 0 || parsed > maxRetries)
        {
            return false;
        }

        retryCount = (int)parsed;
        return true;
    }

    public async Task RouteToRetryStageAsync(
        ConsumerQueueRegistration registration,
        DeliverySnapshot delivery,
        RetryQueueStage stage,
        int nextRetryCount,
        string? resolvedEventType,
        string? traceParent,
        Exception failure,
        CancellationToken cancellationToken)
    {
        string targetQueue = $"{registration.QueueName}{stage.Suffix}";
        BasicProperties properties = BuildTransferProperties(
            registration,
            delivery,
            retryCount: nextRetryCount,
            failureReason: null,
            traceParent: traceParent,
            failure: failure);

        try
        {
            await PublishConfirmedMandatoryAsync(
                exchange: string.Empty,
                routingKey: targetQueue,
                properties: properties,
                body: delivery.Body,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            RecordTransferFailure(registration, resolvedEventType, targetKind: "retry", ex);
            throw;
        }

        // Count retry transfer ONLY AFTER broker confirmation succeeds.
        MessagingConsumerTelemetry.MessagesRetries.Add(
            1,
            new KeyValuePair<string, object?>("orbit.messaging.module", registration.ConsumerModule),
            new KeyValuePair<string, object?>("orbit.messaging.queue", registration.QueueName),
            new KeyValuePair<string, object?>("orbit.messaging.event_type", resolvedEventType ?? "unknown"),
            new KeyValuePair<string, object?>("orbit.messaging.stage", stage.Suffix));
    }

    public async Task RouteToDeadLetterAsync(
        ConsumerQueueRegistration registration,
        DeliverySnapshot delivery,
        int currentRetryCount,
        string reasonCode,
        string? resolvedEventType,
        string? traceParent,
        Exception? failure,
        CancellationToken cancellationToken)
    {
        BasicProperties properties = BuildTransferProperties(
            registration,
            delivery,
            retryCount: currentRetryCount,
            failureReason: reasonCode,
            traceParent: traceParent,
            failure: failure);

        try
        {
            await PublishConfirmedMandatoryAsync(
                exchange: _rabbitMqOptions.DeadLetterExchangeName,
                routingKey: registration.QueueName,
                properties: properties,
                body: delivery.Body,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            RecordTransferFailure(registration, resolvedEventType, targetKind: "dlq", ex);
            throw;
        }

        // Count DLQ transfer ONLY AFTER broker confirmation succeeds.
        MessagingConsumerTelemetry.MessagesDlq.Add(
            1,
            new KeyValuePair<string, object?>("orbit.messaging.module", registration.ConsumerModule),
            new KeyValuePair<string, object?>("orbit.messaging.queue", registration.QueueName),
            new KeyValuePair<string, object?>("orbit.messaging.event_type", resolvedEventType ?? "unknown"),
            new KeyValuePair<string, object?>("orbit.messaging.reason", reasonCode));
    }

    private static void RecordTransferFailure(
        ConsumerQueueRegistration registration,
        string? resolvedEventType,
        string targetKind,
        Exception exception)
    {
        MessagingConsumerTelemetry.TransferFailures.Add(
            1,
            new KeyValuePair<string, object?>("orbit.messaging.module", registration.ConsumerModule),
            new KeyValuePair<string, object?>("orbit.messaging.queue", registration.QueueName),
            new KeyValuePair<string, object?>("orbit.messaging.event_type", resolvedEventType ?? "unknown"),
            new KeyValuePair<string, object?>("orbit.messaging.target_kind", targetKind),
            new KeyValuePair<string, object?>("orbit.messaging.failure_kind", exception.GetType().Name));
    }

    private BasicProperties BuildTransferProperties(
        ConsumerQueueRegistration registration,
        DeliverySnapshot delivery,
        int retryCount,
        string? failureReason,
        string? traceParent,
        Exception? failure)
    {
        var headers = new Dictionary<string, object?>(delivery.Headers, StringComparer.Ordinal)
        {
            [ConsumerHeaderNames.RetryCount] = retryCount,
            [ConsumerHeaderNames.OriginalQueue] = ConsumerHeaderSanitizer.Sanitize(registration.QueueName, ConsumerHeaderSanitizer.MaxMetadataLength),
            [ConsumerHeaderNames.OriginalRoutingKey] = ConsumerHeaderSanitizer.Sanitize(delivery.RoutingKey, ConsumerHeaderSanitizer.MaxMetadataLength),
            [ConsumerHeaderNames.FailedAt] = _timeProvider.GetUtcNow().ToString("O")
        };

        if (!string.IsNullOrWhiteSpace(traceParent))
        {
            headers[ConsumerHeaderNames.TraceParent] = ConsumerHeaderSanitizer.Sanitize(traceParent, ConsumerHeaderSanitizer.MaxMetadataLength);
        }

        if (!string.IsNullOrWhiteSpace(failureReason))
        {
            headers[ConsumerHeaderNames.FailureReason] = ConsumerHeaderSanitizer.Sanitize(failureReason, ConsumerHeaderSanitizer.MaxMetadataLength);
        }

        if (failure is not null)
        {
            headers[ConsumerHeaderNames.LastError] = ConsumerHeaderSanitizer.Sanitize(failure.Message, ConsumerHeaderSanitizer.MaxErrorLength);
            headers[ConsumerHeaderNames.LastErrorType] = ConsumerHeaderSanitizer.Sanitize(failure.GetType().Name, ConsumerHeaderSanitizer.MaxMetadataLength);
        }

        return new BasicProperties
        {
            DeliveryMode = DeliveryModes.Persistent,
            MessageId = string.IsNullOrWhiteSpace(delivery.MessageId) ? Guid.CreateVersion7().ToString("D") : delivery.MessageId,
            Type = delivery.Type,
            CorrelationId = delivery.CorrelationId,
            ContentType = string.IsNullOrWhiteSpace(delivery.ContentType) ? "application/json" : delivery.ContentType,
            ContentEncoding = string.IsNullOrWhiteSpace(delivery.ContentEncoding) ? "utf-8" : delivery.ContentEncoding,
            Timestamp = delivery.Timestamp.UnixTime != 0
                ? delivery.Timestamp
                : new AmqpTimestamp(_timeProvider.GetUtcNow().ToUnixTimeSeconds()),
            Headers = headers
        };
    }

    private async Task PublishConfirmedMandatoryAsync(
        string exchange,
        string routingKey,
        BasicProperties properties,
        ReadOnlyMemory<byte> body,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        PooledTransferChannel? leased = null;
        bool returnToPool = false;

        await _channelSlots.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            leased = await RentChannelAsync(cancellationToken).ConfigureAwait(false);
            leased.ResetReturnCapture(properties.MessageId!);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(_consumerOptions.PublishConfirmTimeout);

            try
            {
                // ALWAYS force mandatory: true for retry and DLQ transfers independently of general RabbitMqOptions.Mandatory.
                await leased.Channel.BasicPublishAsync(
                    exchange: exchange,
                    routingKey: routingKey,
                    mandatory: true,
                    basicProperties: properties,
                    body: body,
                    cancellationToken: timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException ex)
            {
                throw new PublishConfirmTimeoutException(_consumerOptions.PublishConfirmTimeout, ex);
            }
            catch (PublishReturnException ex)
            {
                returnToPool = leased.Channel.IsOpen;
                _ = leased.ConsumeReturnedArgs();
                throw new UnroutableMessageException(
                    string.IsNullOrWhiteSpace(ex.Exchange) ? exchange : ex.Exchange,
                    string.IsNullOrWhiteSpace(ex.RoutingKey) ? routingKey : ex.RoutingKey,
                    string.IsNullOrWhiteSpace(ex.ReplyText) ? ex.Message : ex.ReplyText);
            }
            catch (PublishException ex) when (ex.IsReturn)
            {
                returnToPool = leased.Channel.IsOpen;
                BasicReturnEventArgs? returnedArgs = leased.ConsumeReturnedArgs();
                throw new UnroutableMessageException(exchange, routingKey, returnedArgs?.ReplyText ?? ex.Message);
            }
            catch (PublishException ex)
            {
                returnToPool = leased.Channel.IsOpen;
                throw new BrokerNackException($"RabbitMQ NACKed retry/DLQ publish to '{exchange}/{routingKey}'.", ex);
            }
            catch (Exception ex) when (ex is BrokerUnreachableException or AlreadyClosedException or OperationInterruptedException or IOException or TimeoutException)
            {
                throw new BrokerUnavailableException($"RabbitMQ connection/channel failed during retry/DLQ publish to '{exchange}/{routingKey}'.", ex);
            }

            returnToPool = leased.Channel.IsOpen;

            if (leased.ConsumeReturnedArgs() is { } returned)
            {
                throw new UnroutableMessageException(exchange, routingKey, returned.ReplyText);
            }
        }
        finally
        {
            if (leased is not null)
            {
                if (returnToPool && leased.Channel.IsOpen && Volatile.Read(ref _disposed) == 0)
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

    private async ValueTask<PooledTransferChannel> RentChannelAsync(CancellationToken cancellationToken)
    {
        while (_channelPool.TryTake(out PooledTransferChannel? pooled))
        {
            if (pooled.Channel.IsOpen)
            {
                return pooled;
            }

            await pooled.DisposeAsync().ConfigureAwait(false);
        }

        IChannel channel = await _connectionProvider.CreatePublishChannelAsync(cancellationToken).ConfigureAwait(false);
        return new PooledTransferChannel(channel);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        while (_channelPool.TryTake(out PooledTransferChannel? pooled))
        {
            await pooled.DisposeAsync().ConfigureAwait(false);
        }

        _channelSlots.Dispose();
    }

    private sealed class PooledTransferChannel : IAsyncDisposable
    {
        private readonly AsyncEventHandler<BasicReturnEventArgs> _returnHandler;
        private string? _expectedMessageId;
        private BasicReturnEventArgs? _returnedArgs;

        public PooledTransferChannel(IChannel channel)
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
