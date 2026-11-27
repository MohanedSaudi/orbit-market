using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Text;

using Dapper;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;
using Orbit.BuildingBlocks.Infrastructure.Tests.Messaging.Publisher;

using RabbitMQ.Client;

namespace Orbit.BuildingBlocks.Infrastructure.Tests.Messaging.Consumer;

[Collection(MessagingPublisherTestSuite.Name)]
[Trait("Category", "Integration")]
public sealed class RetryAndDeadLetterQueueTests(PostgresFixture postgres, RabbitMqFixture rabbitMq)
{
    [Fact]
    public async Task TransientFailure_RetriesViaRetryQueueAndSucceedsOnAttempt2()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"retry_ok_{suffix}";
        string producerModule = $"ord_{suffix}";
        string consumerModule = $"inv_{suffix}";
        string queueName = $"{consumerModule}.on-{producerModule}";
        string eventType = $"ordering.order-placed-{suffix}";

        await ConsumerTestHelper.CreateConsumerSchemaAsync(postgres.AdminConnectionString, schema, ct);

        var rabbitOptions = new RabbitMqOptions { ConnectionString = rabbitMq.ConnectionString, Mandatory = true };
        await using var connectionProvider = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        await ConsumerTestHelper.DeclareFastTopologyAsync(connectionProvider, producerModule, queueName, [eventType], ConsumerTestHelper.FastRetryStages, ct);

        long retryCounter = 0;
        long dlqCounter = 0;
        using var meterListener = CreateRetryDlqMeterListener(queueName, () => Interlocked.Increment(ref retryCounter), () => Interlocked.Increment(ref dlqCounter));

        var observedAttempts = new ConcurrentQueue<(int Attempt, int RetryCount)>();
        int invocation = 0;

        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>(eventType, version: 1);

        await using ServiceProvider services = ConsumerTestHelper.BuildEfConsumerServices(
            postgres.AdminConnectionString,
            schema,
            sc => sc.AddScoped<IIntegrationEventHandler<TestOrderGroupPlacedEvent>>(sp =>
                new FailNTimesEfHandler(
                    sp.GetRequiredService<ConsumerTestDbContext>(),
                    TimeProvider.System,
                    failCount: 1,
                    counter: () => Interlocked.Increment(ref invocation),
                    onObserved: observedAttempts.Enqueue)));

        var queueRegistration = ConsumerQueueRegistration.ForEfCore<ConsumerTestDbContext>(queueName, consumerModule, schema, producerModule, [eventType]);
        await using var host = new RabbitMqConsumerHost(
            connectionProvider, rabbitOptions, new RabbitMqConsumerOptions { RetryStages = ConsumerTestHelper.FastRetryStages },
            [queueRegistration], registry, services.GetRequiredService<IServiceScopeFactory>(),
            new SystemTextJsonEnvelopeSerializer(), TimeProvider.System, NullLogger<RabbitMqConsumerHost>.Instance);

        await host.StartAsync(ct);
        await host.WaitUntilReadyAsync(ct);

        await using var publisher = ConsumerTestHelper.CreatePublisher(connectionProvider, rabbitOptions);
        IntegrationEventEnvelope envelope = IntegrationEventEnvelope.Create(
            Guid.CreateVersion7(), eventType, 1, TimeProvider.System.GetUtcNow(), "corr-r1", "cause-r1", null,
            Guid.CreateVersion7().ToString("D"), 1, $$"""{"orderGroupId":"{{Guid.CreateVersion7()}}","totalAmount":80.00}""");

        await publisher.PublishEnvelopeAsync(envelope, producerModule, eventType, ct);

        bool succeeded = await ConsumerTestHelper.WaitUntilAsync(
            async () => await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "consumed_orders", ct) == 1,
            TimeSpan.FromSeconds(10),
            ct);
        Assert.True(succeeded);

        await host.StopAsync(ct);

        Assert.Equal([(1, 0), (2, 1)], observedAttempts.ToArray());
        Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "inbox_messages", ct));
        Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "consumed_orders", ct));
        Assert.Equal(1, Volatile.Read(ref retryCounter));
        Assert.Equal(0, Volatile.Read(ref dlqCounter));

        await using IChannel inspect = await connectionProvider.CreateChannelAsync(ct);
        Assert.Null(await inspect.BasicGetAsync($"{queueName}.dlq", autoAck: true, cancellationToken: ct));
    }

    [Fact]
    public async Task PersistentFailure_TraversesAllFiveRetryStages_SixNormalAttempts_ThenParksInDlqWithMetadata()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"retry_dlq_{suffix}";
        string producerModule = $"ord_{suffix}";
        string consumerModule = $"inv_{suffix}";
        string queueName = $"{consumerModule}.on-{producerModule}";
        string eventType = $"ordering.order-placed-{suffix}";

        await ConsumerTestHelper.CreateConsumerSchemaAsync(postgres.AdminConnectionString, schema, ct);

        var rabbitOptions = new RabbitMqOptions { ConnectionString = rabbitMq.ConnectionString, Mandatory = true };
        await using var connectionProvider = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        await ConsumerTestHelper.DeclareFastTopologyAsync(connectionProvider, producerModule, queueName, [eventType], ConsumerTestHelper.FastRetryStages, ct);

        long retryCounter = 0;
        long dlqCounter = 0;
        using var meterListener = CreateRetryDlqMeterListener(queueName, () => Interlocked.Increment(ref retryCounter), () => Interlocked.Increment(ref dlqCounter));

        var observedAttempts = new ConcurrentQueue<(int Attempt, int RetryCount)>();
        int invocation = 0;

        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>(eventType, version: 1);

        await using ServiceProvider services = ConsumerTestHelper.BuildEfConsumerServices(
            postgres.AdminConnectionString,
            schema,
            sc => sc.AddScoped<IIntegrationEventHandler<TestOrderGroupPlacedEvent>>(sp =>
                new FailNTimesEfHandler(
                    sp.GetRequiredService<ConsumerTestDbContext>(),
                    TimeProvider.System,
                    failCount: 100,
                    counter: () => Interlocked.Increment(ref invocation),
                    onObserved: observedAttempts.Enqueue)));

        var queueRegistration = ConsumerQueueRegistration.ForEfCore<ConsumerTestDbContext>(queueName, consumerModule, schema, producerModule, [eventType]);
        await using var host = new RabbitMqConsumerHost(
            connectionProvider, rabbitOptions, new RabbitMqConsumerOptions { RetryStages = ConsumerTestHelper.FastRetryStages },
            [queueRegistration], registry, services.GetRequiredService<IServiceScopeFactory>(),
            new SystemTextJsonEnvelopeSerializer(), TimeProvider.System, NullLogger<RabbitMqConsumerHost>.Instance);

        await host.StartAsync(ct);
        await host.WaitUntilReadyAsync(ct);

        string expectedTraceParent = $"00-{ActivityTraceId.CreateRandom()}-{ActivitySpanId.CreateRandom()}-01";
        Guid eventId = Guid.CreateVersion7();
        Guid orderGroupId = Guid.CreateVersion7();

        await using var publisher = ConsumerTestHelper.CreatePublisher(connectionProvider, rabbitOptions);
        IntegrationEventEnvelope envelope = IntegrationEventEnvelope.Create(
            eventId, eventType, 1, TimeProvider.System.GetUtcNow(), "corr-dlq", "cause-dlq", expectedTraceParent,
            orderGroupId.ToString("D"), 4, $$"""{"orderGroupId":"{{orderGroupId}}","totalAmount":500.00}""");

        await publisher.PublishEnvelopeAsync(envelope, producerModule, eventType, ct);

        BasicGetResult? dlqMessage = await ConsumerTestHelper.WaitForQueueMessageAsync(
            connectionProvider, $"{queueName}.dlq", TimeSpan.FromSeconds(15), ct);

        await host.StopAsync(ct);

        Assert.NotNull(dlqMessage);
        // Option 1A: initial attempt (retryCount=0) + 5 retries (retryCount=1..5) = 6 normal handler attempts!
        Assert.Equal([(1, 0), (2, 1), (3, 2), (4, 3), (5, 4), (6, 5)], observedAttempts.ToArray());
        Assert.Equal(5, Volatile.Read(ref retryCounter));
        Assert.Equal(1, Volatile.Read(ref dlqCounter));

        // Zero committed rows because every failed attempt rolled back!
        Assert.Equal(0, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "inbox_messages", ct));
        Assert.Equal(0, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "consumed_orders", ct));

        // Verify DLQ preserves original envelope + failure metadata headers.
        IntegrationEventEnvelope dlqEnvelope = new SystemTextJsonEnvelopeSerializer().DeserializeEnvelope(dlqMessage.Body);
        Assert.Equal(eventId, dlqEnvelope.EventId);
        Assert.Equal(eventType, dlqEnvelope.Type);
        Assert.Equal("corr-dlq", dlqEnvelope.CorrelationId);
        Assert.Equal("cause-dlq", dlqEnvelope.CausationId);
        Assert.Equal(expectedTraceParent, dlqEnvelope.TraceParent);

        IDictionary<string, object?>? headers = dlqMessage.BasicProperties.Headers;
        Assert.NotNull(headers);
        Assert.Equal(5, Convert.ToInt32(headers[ConsumerHeaderNames.RetryCount], CultureInfo.InvariantCulture));
        Assert.Equal(ConsumerFailureReasons.RetriesExhausted, ReadHeaderString(headers[ConsumerHeaderNames.FailureReason]));
        Assert.Equal(queueName, ReadHeaderString(headers[ConsumerHeaderNames.OriginalQueue]));
        Assert.Contains("Simulated transient failure", ReadHeaderString(headers[ConsumerHeaderNames.LastError]), StringComparison.Ordinal);
        Assert.Equal(nameof(InvalidOperationException), ReadHeaderString(headers[ConsumerHeaderNames.LastErrorType]));
        Assert.Equal(expectedTraceParent, ReadHeaderString(headers[ConsumerHeaderNames.TraceParent]));
    }

    [Fact]
    public async Task PoisonAndNonRetryableMessages_RouteImmediatelyToDlqWithoutRetrying()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"poison_{suffix}";
        string producerModule = $"ord_{suffix}";
        string consumerModule = $"inv_{suffix}";
        string queueName = $"{consumerModule}.on-{producerModule}";
        string validEventType = $"ordering.order-placed-{suffix}";

        await ConsumerTestHelper.CreateConsumerSchemaAsync(postgres.AdminConnectionString, schema, ct);

        var rabbitOptions = new RabbitMqOptions { ConnectionString = rabbitMq.ConnectionString, Mandatory = true };
        await using var connectionProvider = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        await ConsumerTestHelper.DeclareFastTopologyAsync(connectionProvider, producerModule, queueName, ["#"], ConsumerTestHelper.FastRetryStages, ct);

        long retryCounter = 0;
        long dlqCounter = 0;
        using var meterListener = CreateRetryDlqMeterListener(queueName, () => Interlocked.Increment(ref retryCounter), () => Interlocked.Increment(ref dlqCounter));

        int nonRetryableHandlerCalls = 0;
        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>(validEventType, version: 1);

        await using ServiceProvider services = ConsumerTestHelper.BuildDapperConsumerServices(
            postgres.AdminConnectionString,
            sc => sc.AddScoped<IIntegrationEventHandler<TestOrderGroupPlacedEvent>>(_ =>
                new NonRetryableTestHandler(() => Interlocked.Increment(ref nonRetryableHandlerCalls))));

        var queueRegistration = ConsumerQueueRegistration.ForDapper(queueName, consumerModule, schema, producerModule, ["#"]);
        await using var host = new RabbitMqConsumerHost(
            connectionProvider, rabbitOptions, new RabbitMqConsumerOptions { RetryStages = ConsumerTestHelper.FastRetryStages },
            [queueRegistration], registry, services.GetRequiredService<IServiceScopeFactory>(),
            new SystemTextJsonEnvelopeSerializer(), TimeProvider.System, NullLogger<RabbitMqConsumerHost>.Instance);

        await host.StartAsync(ct);
        await host.WaitUntilReadyAsync(ct);

        await using IChannel pub = await connectionProvider.CreatePublishChannelAsync(ct);
        string exchange = $"orbit.{producerModule}";

        // 1. Malformed non-JSON raw bytes (must be preserved byte-for-byte in DLQ).
        byte[] rawCorruptBody = Encoding.UTF8.GetBytes("<<<NOT_VALID_JSON_AT_ALL>>>");
        await pub.BasicPublishAsync(exchange, "ordering.raw", true, new BasicProperties { DeliveryMode = DeliveryModes.Persistent }, rawCorruptBody, ct);

        // 2. Unknown event type.
        IntegrationEventEnvelope unknownTypeEnv = IntegrationEventEnvelope.Create(
            Guid.CreateVersion7(), "ordering.does-not-exist", 1, TimeProvider.System.GetUtcNow(), null, null, null, "agg-1", 1, "{}");
        await pub.BasicPublishAsync(exchange, "ordering.does-not-exist", true, new BasicProperties { DeliveryMode = DeliveryModes.Persistent },
            new SystemTextJsonEnvelopeSerializer().SerializeEnvelope(unknownTypeEnv), ct);

        // 3. Known event type, unsupported version.
        IntegrationEventEnvelope badVersionEnv = IntegrationEventEnvelope.Create(
            Guid.CreateVersion7(), validEventType, 99, TimeProvider.System.GetUtcNow(), null, null, null, "agg-1", 1, "{}");
        await pub.BasicPublishAsync(exchange, validEventType, true, new BasicProperties { DeliveryMode = DeliveryModes.Persistent },
            new SystemTextJsonEnvelopeSerializer().SerializeEnvelope(badVersionEnv), ct);

        // 4. Invalid retry metadata header (negative retry count).
        IntegrationEventEnvelope badRetryEnv = IntegrationEventEnvelope.Create(
            Guid.CreateVersion7(), validEventType, 1, TimeProvider.System.GetUtcNow(), null, null, null, "agg-1", 1,
            $$"""{"orderGroupId":"{{Guid.CreateVersion7()}}","totalAmount":10}""");
        var badRetryProps = new BasicProperties
        {
            DeliveryMode = DeliveryModes.Persistent,
            Headers = new Dictionary<string, object?> { [ConsumerHeaderNames.RetryCount] = -5 }
        };
        await pub.BasicPublishAsync(exchange, validEventType, true, badRetryProps,
            new SystemTextJsonEnvelopeSerializer().SerializeEnvelope(badRetryEnv), ct);

        // 5. Explicit NonRetryableIntegrationEventException thrown by handler.
        IntegrationEventEnvelope nonRetryableEnv = IntegrationEventEnvelope.Create(
            Guid.CreateVersion7(), validEventType, 1, TimeProvider.System.GetUtcNow(), null, null, null, "agg-1", 1,
            $$"""{"orderGroupId":"{{Guid.CreateVersion7()}}","totalAmount":10}""");
        await pub.BasicPublishAsync(exchange, validEventType, true, new BasicProperties { DeliveryMode = DeliveryModes.Persistent },
            new SystemTextJsonEnvelopeSerializer().SerializeEnvelope(nonRetryableEnv), ct);

        bool allFiveDeadLettered = await ConsumerTestHelper.WaitUntilAsync(
            () => Task.FromResult(Volatile.Read(ref dlqCounter) == 5),
            TimeSpan.FromSeconds(10),
            ct);
        Assert.True(allFiveDeadLettered);

        await host.StopAsync(ct);

        Assert.Equal(0, Volatile.Read(ref retryCounter));
        Assert.Equal(1, Volatile.Read(ref nonRetryableHandlerCalls));
        Assert.Equal(0, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "inbox_messages", ct));

        List<BasicGetResult> dlqMessages = [];
        await using IChannel inspect = await connectionProvider.CreateChannelAsync(ct);
        while (await inspect.BasicGetAsync($"{queueName}.dlq", autoAck: true, cancellationToken: ct) is { } msg)
        {
            dlqMessages.Add(msg);
        }

        Assert.Equal(5, dlqMessages.Count);

        var reasons = dlqMessages
            .Select(m => ReadHeaderString(m.BasicProperties.Headers![ConsumerHeaderNames.FailureReason]))
            .ToHashSet(StringComparer.Ordinal);

        Assert.Contains(ConsumerFailureReasons.MalformedJson, reasons);
        Assert.Contains(ConsumerFailureReasons.UnknownEventType, reasons);
        Assert.Contains(ConsumerFailureReasons.UnsupportedEventVersion, reasons);
        Assert.Contains(ConsumerFailureReasons.InvalidRetryMetadata, reasons);
        Assert.Contains("custom_business_poison", reasons);

        BasicGetResult malformedMsg = dlqMessages.Single(m =>
            ReadHeaderString(m.BasicProperties.Headers![ConsumerHeaderNames.FailureReason]) == ConsumerFailureReasons.MalformedJson);
        Assert.Equal(rawCorruptBody, malformedMsg.Body.ToArray());
    }

    [Fact]
    public async Task UnroutableRetryTransfer_DoesNotAckOriginalMessage_DoesNotIncrementRetryMetric_AndLeavesNoDbLocksOpen()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"retry_unroutable_{suffix}";
        string producerModule = $"ord_{suffix}";
        string consumerModule = $"inv_{suffix}";
        string queueName = $"{consumerModule}.on-{producerModule}";
        string eventType = $"ordering.order-placed-{suffix}";

        await ConsumerTestHelper.CreateConsumerSchemaAsync(postgres.AdminConnectionString, schema, ct);

        // Intentionally set RabbitMqOptions.Mandatory = false to prove ConsumerRetryRouter FORCES mandatory=true!
        var rabbitOptions = new RabbitMqOptions { ConnectionString = rabbitMq.ConnectionString, Mandatory = false };
        await using var connectionProvider = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);

        // Declare main queue WITHOUT retry queues so retry publish is unroutable!
        await ConsumerTestHelper.DeclareFastTopologyAsync(
            connectionProvider, producerModule, queueName, [eventType], ConsumerTestHelper.FastRetryStages, ct, declareRetryQueues: false);

        long retryCounter = 0;
        long dlqCounter = 0;
        using var meterListener = CreateRetryDlqMeterListener(queueName, () => Interlocked.Increment(ref retryCounter), () => Interlocked.Increment(ref dlqCounter));

        int attempts = 0;
        var firstAttemptDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>(eventType, version: 1);

        await using ServiceProvider services = ConsumerTestHelper.BuildDapperConsumerServices(
            postgres.AdminConnectionString,
            sc => sc.AddScoped<IIntegrationEventHandler<TestOrderGroupPlacedEvent>>(_ =>
                new AlwaysFailingDapperHandler(() =>
                {
                    if (Interlocked.Increment(ref attempts) == 1)
                    {
                        firstAttemptDone.TrySetResult();
                    }
                })));

        var consumerOptions = new RabbitMqConsumerOptions
        {
            RetryStages = ConsumerTestHelper.FastRetryStages,
            ValidateTopologyOnStartup = false,
            RecoveryInitialBackoff = TimeSpan.FromMilliseconds(400),
            RecoveryMaxBackoff = TimeSpan.FromMilliseconds(800)
        };

        var queueRegistration = ConsumerQueueRegistration.ForDapper(queueName, consumerModule, schema, producerModule, [eventType]);
        await using var host = new RabbitMqConsumerHost(
            connectionProvider, rabbitOptions, consumerOptions, [queueRegistration], registry,
            services.GetRequiredService<IServiceScopeFactory>(), new SystemTextJsonEnvelopeSerializer(),
            TimeProvider.System, NullLogger<RabbitMqConsumerHost>.Instance);

        await host.StartAsync(ct);
        await host.WaitUntilReadyAsync(ct);

        Guid eventId = Guid.CreateVersion7();
        await using var publisher = ConsumerTestHelper.CreatePublisher(connectionProvider, rabbitOptions);
        IntegrationEventEnvelope envelope = IntegrationEventEnvelope.Create(
            eventId, eventType, 1, TimeProvider.System.GetUtcNow(), null, null, null,
            Guid.CreateVersion7().ToString("D"), 1, $$"""{"orderGroupId":"{{Guid.CreateVersion7()}}","totalAmount":12.00}""");

        await publisher.PublishEnvelopeAsync(envelope, producerModule, eventType, ct);

        await firstAttemptDone.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
        await Task.Delay(150, ct);

        // While consumer is in recovery backoff after unroutable retry publish, DB must have NO locks on event_id!
        await using (var conn = new NpgsqlConnection(postgres.AdminConnectionString))
        {
            await conn.OpenAsync(ct);
            await using NpgsqlTransaction probeTx = await conn.BeginTransactionAsync(ct);
            int inserted = await conn.ExecuteAsync(new CommandDefinition(
                $$"""
                SET LOCAL lock_timeout = '500ms';
                INSERT INTO "{{schema}}".inbox_messages (
                    event_id, type, version, occurred_at, aggregate_id, aggregate_version, payload, processed_at)
                VALUES (@EventId, @Type, 1, @OccurredAt, 'probe', 1, '{}'::jsonb, @OccurredAt);
                """,
                new { EventId = eventId, Type = eventType, OccurredAt = TimeProvider.System.GetUtcNow() },
                transaction: probeTx,
                cancellationToken: ct));
            Assert.Equal(1, inserted);
            await probeTx.RollbackAsync(ct);
        }

        await host.StopAsync(ct);

        // Retry metric must NOT have incremented because transfer failed; original message must still be preserved in main queue!
        Assert.Equal(0, Volatile.Read(ref retryCounter));
        Assert.Equal(0, Volatile.Read(ref dlqCounter));

        await using IChannel inspect = await connectionProvider.CreateChannelAsync(ct);
        BasicGetResult? preserved = await inspect.BasicGetAsync(queueName, autoAck: true, cancellationToken: ct);
        Assert.NotNull(preserved);
        Assert.Equal(eventId, new SystemTextJsonEnvelopeSerializer().DeserializeEnvelope(preserved.Body).EventId);
    }

    private static MeterListener CreateRetryDlqMeterListener(string queueName, Action onRetry, Action onDlq)
    {
        var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == MessagingTelemetry.MeterName)
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, measurement, tags, _) =>
        {
            bool matchingQueue = false;
            foreach (KeyValuePair<string, object?> tag in tags)
            {
                if (tag.Key == "orbit.messaging.queue" && string.Equals(tag.Value?.ToString(), queueName, StringComparison.Ordinal))
                {
                    matchingQueue = true;
                    break;
                }
            }

            if (!matchingQueue)
            {
                return;
            }

            if (instrument.Name == MessagingConsumerTelemetry.MessagesRetriesCounterName)
            {
                for (long i = 0; i < measurement; i++)
                {
                    onRetry();
                }
            }
            else if (instrument.Name == MessagingConsumerTelemetry.MessagesDlqCounterName)
            {
                for (long i = 0; i < measurement; i++)
                {
                    onDlq();
                }
            }
        });
        listener.Start();
        return listener;
    }

    private static string ReadHeaderString(object? value) => value switch
    {
        byte[] bytes => Encoding.UTF8.GetString(bytes),
        ReadOnlyMemory<byte> mem => Encoding.UTF8.GetString(mem.Span),
        string text => text,
        _ => value?.ToString() ?? string.Empty
    };

    private sealed class FailNTimesEfHandler(
        ConsumerTestDbContext db,
        TimeProvider timeProvider,
        int failCount,
        Func<int> counter,
        Action<(int Attempt, int RetryCount)> onObserved)
        : IIntegrationEventHandler<TestOrderGroupPlacedEvent>
    {
        public Task HandleAsync(ConsumeContext<TestOrderGroupPlacedEvent> context, CancellationToken cancellationToken)
        {
            onObserved((context.Attempt, context.RetryCount));
            db.ConsumedOrders.Add(ConsumedOrderAggregate.Create(
                context.Message.OrderGroupId, context.Message.TotalAmount, $"attempt:{context.Attempt}", false, timeProvider));

            int current = counter();
            if (current <= failCount)
            {
                throw new InvalidOperationException($"Simulated transient failure #{current}");
            }

            return Task.CompletedTask;
        }
    }

    private sealed class NonRetryableTestHandler(Action onHandle)
        : IIntegrationEventHandler<TestOrderGroupPlacedEvent>
    {
        public Task HandleAsync(ConsumeContext<TestOrderGroupPlacedEvent> context, CancellationToken cancellationToken)
        {
            onHandle();
            throw new NonRetryableIntegrationEventException("custom_business_poison", "Permanent invalid payload.");
        }
    }

    private sealed class AlwaysFailingDapperHandler(Action onHandle)
        : IIntegrationEventHandler<TestOrderGroupPlacedEvent>
    {
        public Task HandleAsync(ConsumeContext<TestOrderGroupPlacedEvent> context, CancellationToken cancellationToken)
        {
            onHandle();
            throw new InvalidOperationException("Simulated transient DB/business failure.");
        }
    }
}
