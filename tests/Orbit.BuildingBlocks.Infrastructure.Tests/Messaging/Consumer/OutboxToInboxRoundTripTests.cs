using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;

using Dapper;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.BuildingBlocks.Infrastructure.Tests.Messaging.Publisher;
using Orbit.Worker.Outbox;

using RabbitMQ.Client;

namespace Orbit.BuildingBlocks.Infrastructure.Tests.Messaging.Consumer;

[Collection(MessagingPublisherTestSuite.Name)]
[Trait("Category", "Integration")]
public sealed class OutboxToInboxRoundTripTests(PostgresFixture postgres, RabbitMqFixture rabbitMq)
{
    [Fact]
    public async Task OutboxToRabbitMqToConsumerToInbox_PropagatesTraceIdMetadataAndRecordsMetrics()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string producerSchema = $"rt_prod_{suffix}";
        string consumerSchema = $"rt_cons_{suffix}";
        string producerModule = $"ord_{suffix}";
        string consumerModule = $"inv_{suffix}";
        string queueName = $"{consumerModule}.on-{producerModule}";
        string eventType = $"ordering.order-placed-{suffix}";

        await ConsumerTestHelper.CreateConsumerSchemaAsync(postgres.AdminConnectionString, producerSchema, ct);
        await ConsumerTestHelper.CreateConsumerSchemaAsync(postgres.AdminConnectionString, consumerSchema, ct);

        var rabbitOptions = new RabbitMqOptions { ConnectionString = rabbitMq.ConnectionString, Mandatory = true };
        await using var connectionProvider = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        await ConsumerTestHelper.DeclareFastTopologyAsync(
            connectionProvider,
            producerModule,
            queueName,
            [eventType],
            ConsumerTestHelper.FastRetryStages,
            ct);

        // Capture consumer Activity spans and metrics.
        var capturedActivities = new ConcurrentBag<Activity>();
        using var activityListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == MessagingTelemetry.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => capturedActivities.Add(activity)
        };
        ActivitySource.AddActivityListener(activityListener);

        long consumedCount = 0;
        long processingDurationSamples = 0;
        long transactionDurationSamples = 0;
        long inFlightNet = 0;

        using var meterListener = new MeterListener();
        meterListener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == MessagingTelemetry.MeterName)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        meterListener.SetMeasurementEventCallback<long>((instrument, measurement, tags, _) =>
        {
            if (!HasQueueTag(tags, queueName))
            {
                return;
            }

            if (instrument.Name == MessagingConsumerTelemetry.MessagesConsumedCounterName)
            {
                Interlocked.Add(ref consumedCount, measurement);
            }
            else if (instrument.Name == MessagingConsumerTelemetry.MessagesInFlightCounterName)
            {
                Interlocked.Add(ref inFlightNet, measurement);
            }
        });
        meterListener.SetMeasurementEventCallback<double>((instrument, _, tags, _) =>
        {
            if (!HasQueueTag(tags, queueName))
            {
                return;
            }

            if (instrument.Name == MessagingConsumerTelemetry.ProcessingDurationHistogramName)
            {
                Interlocked.Increment(ref processingDurationSamples);
            }
            else if (instrument.Name == MessagingConsumerTelemetry.TransactionDurationHistogramName)
            {
                Interlocked.Increment(ref transactionDurationSamples);
            }
        });
        meterListener.Start();

        var receivedContexts = new ConcurrentQueue<ConsumeContext<TestOrderGroupPlacedEvent>>();

        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>(eventType, version: 1);

        await using ServiceProvider services = ConsumerTestHelper.BuildEfConsumerServices(
            postgres.AdminConnectionString,
            consumerSchema,
            sc => sc.AddScoped<IIntegrationEventHandler<TestOrderGroupPlacedEvent>>(sp =>
                new RecordingEfHandler(
                    sp.GetRequiredService<ConsumerTestDbContext>(),
                    TimeProvider.System,
                    receivedContexts)));

        var consumerOptions = new RabbitMqConsumerOptions { RetryStages = ConsumerTestHelper.FastRetryStages };
        var queueRegistration = ConsumerQueueRegistration.ForEfCore<ConsumerTestDbContext>(
            queueName,
            consumerModule,
            consumerSchema,
            producerModule,
            [eventType]);

        await using var consumerHost = new RabbitMqConsumerHost(
            connectionProvider,
            rabbitOptions,
            consumerOptions,
            [queueRegistration],
            registry,
            services.GetRequiredService<IServiceScopeFactory>(),
            new SystemTextJsonEnvelopeSerializer(),
            TimeProvider.System,
            NullLogger<RabbitMqConsumerHost>.Instance);

        await consumerHost.StartAsync(ct);
        await consumerHost.WaitUntilReadyAsync(ct);

        // Seed outbox row in producer schema with an explicit W3C traceparent.
        ActivityTraceId expectedTraceId = ActivityTraceId.CreateRandom();
        ActivitySpanId rootSpanId = ActivitySpanId.CreateRandom();
        string rootTraceParent = $"00-{expectedTraceId}-{rootSpanId}-01";

        Guid eventId = Guid.CreateVersion7();
        Guid orderGroupId = Guid.CreateVersion7();
        string payloadJson = JsonSerializer.Serialize(
            new TestOrderGroupPlacedEvent(orderGroupId, 199.95m),
            ConsumerTestHelper.WebJsonOptions);

        await using (var conn = new NpgsqlConnection(postgres.AdminConnectionString))
        {
            await conn.OpenAsync(ct);
            await conn.ExecuteAsync(new CommandDefinition(
                $"""
                INSERT INTO "{producerSchema}".outbox_messages (
                    event_id, type, version, occurred_at, correlation_id, causation_id,
                    trace_parent, aggregate_id, aggregate_version, payload, processed_at, error)
                VALUES (
                    @EventId, @Type, 1, @OccurredAt, 'corr-rt-1', 'cause-rt-1',
                    @TraceParent, @AggregateId, 7, CAST(@Payload AS jsonb), NULL, NULL);
                """,
                new
                {
                    EventId = eventId,
                    Type = eventType,
                    OccurredAt = TimeProvider.System.GetUtcNow(),
                    TraceParent = rootTraceParent,
                    AggregateId = orderGroupId.ToString("D"),
                    Payload = payloadJson
                },
                cancellationToken: ct));
        }

        // Run OutboxBatchProcessor to publish producer outbox row to RabbitMQ.
        await using var publisher = ConsumerTestHelper.CreatePublisher(connectionProvider, rabbitOptions);
        await using var producerDataSource = NpgsqlDataSource.Create(postgres.AdminConnectionString);
        await using var producerConnectionFactory = new NpgsqlConnectionFactory(producerDataSource);
        var batchProcessor = new OutboxBatchProcessor(
            publisher,
            new OutboxPublisherOptions { BatchSize = 10 },
            TimeProvider.System,
            NullLogger<OutboxBatchProcessor>.Instance);

        OutboxBatchResult batchResult = await batchProcessor.ProcessBatchAsync(
            new OutboxSchemaRegistration(producerModule, producerSchema, producerConnectionFactory),
            ct);
        Assert.Equal(1, batchResult.PublishedCount);

        bool persisted = await ConsumerTestHelper.WaitUntilAsync(
            async () => await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, consumerSchema, "consumed_orders", ct) == 1,
            TimeSpan.FromSeconds(10),
            ct);
        Assert.True(persisted);

        await consumerHost.StopAsync(ct);

        Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, consumerSchema, "inbox_messages", ct));
        Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, consumerSchema, "consumed_orders", ct));

        Assert.True(receivedContexts.TryDequeue(out ConsumeContext<TestOrderGroupPlacedEvent>? ctx));
        Assert.Equal(eventId, ctx.EventId);
        Assert.Equal(orderGroupId.ToString("D"), ctx.AggregateId);
        Assert.Equal(7L, ctx.AggregateVersion);
        Assert.Equal("corr-rt-1", ctx.CorrelationId);
        Assert.Equal("cause-rt-1", ctx.CausationId);
        Assert.Equal(1, ctx.Attempt);
        Assert.Equal(0, ctx.RetryCount);
        Assert.Equal(orderGroupId, ctx.Message.OrderGroupId);
        Assert.Equal(199.95m, ctx.Message.TotalAmount);

        Activity? producerActivity = capturedActivities.FirstOrDefault(a =>
            a.OperationName == "messaging.publish" && a.GetTagItem("messaging.message.id")?.ToString() == eventId.ToString("D"));
        Activity? consumerActivity = capturedActivities.FirstOrDefault(a =>
            a.OperationName == "messaging.consume" && a.GetTagItem("messaging.message.id")?.ToString() == eventId.ToString("D"));

        Assert.NotNull(producerActivity);
        Assert.NotNull(consumerActivity);
        Assert.Equal(ActivityKind.Consumer, consumerActivity.Kind);
        Assert.Equal(expectedTraceId, producerActivity.TraceId);
        Assert.Equal(expectedTraceId, consumerActivity.TraceId);
        Assert.Equal(producerActivity.SpanId, consumerActivity.ParentSpanId);

        Assert.Equal(1, Volatile.Read(ref consumedCount));
        Assert.True(Volatile.Read(ref processingDurationSamples) >= 1);
        Assert.True(Volatile.Read(ref transactionDurationSamples) >= 1);
        Assert.Equal(0, Volatile.Read(ref inFlightNet));
    }

    [Fact]
    public async Task TracePropagation_WithoutActivityListener_PreservesTraceParentFromEnvelopeFallbackIntoCascadingOutbox()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string consumerSchema = $"rt_notrace_{suffix}";
        string producerModule = $"ord_{suffix}";
        string consumerModule = $"inv_{suffix}";
        string queueName = $"{consumerModule}.on-{producerModule}";
        string eventType = $"ordering.order-placed-{suffix}";

        await ConsumerTestHelper.CreateConsumerSchemaAsync(postgres.AdminConnectionString, consumerSchema, ct);

        var rabbitOptions = new RabbitMqOptions { ConnectionString = rabbitMq.ConnectionString, Mandatory = true };
        await using var connectionProvider = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        await ConsumerTestHelper.DeclareFastTopologyAsync(
            connectionProvider,
            producerModule,
            queueName,
            [eventType],
            ConsumerTestHelper.FastRetryStages,
            ct);

        var receivedContexts = new ConcurrentQueue<ConsumeContext<TestOrderGroupPlacedEvent>>();
        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>(eventType, version: 1);

        await using ServiceProvider services = ConsumerTestHelper.BuildEfConsumerServices(
            postgres.AdminConnectionString,
            consumerSchema,
            sc => sc.AddScoped<IIntegrationEventHandler<TestOrderGroupPlacedEvent>>(sp =>
                new RecordingEfHandler(
                    sp.GetRequiredService<ConsumerTestDbContext>(),
                    TimeProvider.System,
                    receivedContexts,
                    raiseCascadingEvent: true)));

        var consumerOptions = new RabbitMqConsumerOptions { RetryStages = ConsumerTestHelper.FastRetryStages };
        var queueRegistration = ConsumerQueueRegistration.ForEfCore<ConsumerTestDbContext>(
            queueName,
            consumerModule,
            consumerSchema,
            producerModule,
            [eventType]);

        await using var consumerHost = new RabbitMqConsumerHost(
            connectionProvider,
            rabbitOptions,
            consumerOptions,
            [queueRegistration],
            registry,
            services.GetRequiredService<IServiceScopeFactory>(),
            new SystemTextJsonEnvelopeSerializer(),
            TimeProvider.System,
            NullLogger<RabbitMqConsumerHost>.Instance);

        await consumerHost.StartAsync(ct);
        await consumerHost.WaitUntilReadyAsync(ct);

        // Publish raw envelope WITHOUT AMQP traceparent header so consumer must fall back to envelope.TraceParent.
        string expectedTraceParent = $"00-{ActivityTraceId.CreateRandom()}-{ActivitySpanId.CreateRandom()}-01";
        Guid eventId = Guid.CreateVersion7();
        Guid orderGroupId = Guid.CreateVersion7();
        string payloadJson = JsonSerializer.Serialize(
            new TestOrderGroupPlacedEvent(orderGroupId, 42m),
            ConsumerTestHelper.WebJsonOptions);

        IntegrationEventEnvelope envelope = IntegrationEventEnvelope.Create(
            eventId: eventId,
            type: eventType,
            version: 1,
            occurredAt: TimeProvider.System.GetUtcNow(),
            correlationId: "corr-fallback",
            causationId: "cause-fallback",
            traceParent: expectedTraceParent,
            aggregateId: orderGroupId.ToString("D"),
            aggregateVersion: 1,
            payload: payloadJson);

        ReadOnlyMemory<byte> body = new SystemTextJsonEnvelopeSerializer().SerializeEnvelope(envelope);
        await using (IChannel pubChannel = await connectionProvider.CreatePublishChannelAsync(ct))
        {
            await pubChannel.BasicPublishAsync(
                exchange: $"orbit.{producerModule}",
                routingKey: eventType,
                mandatory: true,
                basicProperties: new BasicProperties { DeliveryMode = DeliveryModes.Persistent, MessageId = eventId.ToString("D") },
                body: body,
                cancellationToken: ct);
        }

        bool done = await ConsumerTestHelper.WaitUntilAsync(
            async () => await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, consumerSchema, "outbox_messages", ct) == 1,
            TimeSpan.FromSeconds(10),
            ct);
        Assert.True(done);
        await consumerHost.StopAsync(ct);

        Assert.True(receivedContexts.TryDequeue(out ConsumeContext<TestOrderGroupPlacedEvent>? ctx));
        Assert.Equal(expectedTraceParent, ctx.TraceParent);

        await using var conn = new NpgsqlConnection(postgres.AdminConnectionString);
        await conn.OpenAsync(ct);
        var outboxRow = await conn.QuerySingleAsync<(string? CorrelationId, string? CausationId, string? TraceParent)>(
            new CommandDefinition(
                $"""SELECT correlation_id, causation_id, trace_parent FROM "{consumerSchema}".outbox_messages;""",
                cancellationToken: ct));

        Assert.Equal("corr-fallback", outboxRow.CorrelationId);
        Assert.Equal(eventId.ToString("D"), outboxRow.CausationId);
        Assert.Equal(expectedTraceParent, outboxRow.TraceParent);
    }

    private static bool HasQueueTag(ReadOnlySpan<KeyValuePair<string, object?>> tags, string queueName)
    {
        foreach (KeyValuePair<string, object?> tag in tags)
        {
            if (tag.Key == "orbit.messaging.queue" && string.Equals(tag.Value?.ToString(), queueName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private sealed class RecordingEfHandler(
        ConsumerTestDbContext dbContext,
        TimeProvider timeProvider,
        ConcurrentQueue<ConsumeContext<TestOrderGroupPlacedEvent>> sink,
        bool raiseCascadingEvent = false)
        : IIntegrationEventHandler<TestOrderGroupPlacedEvent>
    {
        public Task HandleAsync(ConsumeContext<TestOrderGroupPlacedEvent> context, CancellationToken cancellationToken)
        {
            sink.Enqueue(context);
            dbContext.ConsumedOrders.Add(ConsumedOrderAggregate.Create(
                context.Message.OrderGroupId,
                context.Message.TotalAmount,
                notes: $"event:{context.EventId}",
                raiseCascadingEvent: raiseCascadingEvent,
                timeProvider: timeProvider));
            return Task.CompletedTask;
        }
    }
}
