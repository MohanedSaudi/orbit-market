using System.Data.Common;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Metrics;
using System.Text;

using Dapper;

using Microsoft.Extensions.Logging.Abstractions;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Worker.Outbox;

using RabbitMQ.Client;

namespace Orbit.BuildingBlocks.Infrastructure.Tests.Messaging.Publisher;

[Collection(MessagingPublisherTestSuite.Name)]
[Trait("Category", "Integration")]
public sealed class PublisherConfirmFailureTests(PostgresFixture postgres, RabbitMqFixture rabbitMq)
{
    private const string SampleTraceParent = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01";

    [Fact]
    public async Task PublishEnvelopeAsync_PropagatesHeadersMessageIdAndW3CTraceParent_EvenWithoutActivityListener()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string module = $"ord_{suffix}";
        string queueName = $"pay_{suffix}.on-{module}";
        string routingKey = $"{module}.order-group-placed";

        var options = new RabbitMqOptions
        {
            ConnectionString = rabbitMq.ConnectionString,
            Mandatory = true
        };

        await using var provider = new RabbitMqConnectionProvider(options, NullLogger<RabbitMqConnectionProvider>.Instance);
        var resolver = new DefaultRoutingKeyResolver();
        var initializer = new RabbitMqTopologyInitializer(provider, options, resolver, NullLogger<RabbitMqTopologyInitializer>.Instance);
        await initializer.InitializeAsync([module], [new ConsumerQueueTopology(module, queueName, [routingKey])], ct);

        await using var publisher = new RabbitMqEventPublisher(
            provider,
            options,
            resolver,
            new SystemTextJsonEnvelopeSerializer(),
            TimeProvider.System,
            NullLogger<RabbitMqEventPublisher>.Instance);

        Guid eventId = Guid.CreateVersion7();
        var occurredAt = new DateTimeOffset(2026, 11, 25, 13, 0, 0, TimeSpan.Zero);
        var envelope = IntegrationEventEnvelope.Create(
            eventId: eventId,
            type: routingKey,
            version: 3,
            occurredAt: occurredAt,
            correlationId: "corr-xyz",
            causationId: "cause-abc",
            traceParent: SampleTraceParent,
            aggregateId: "order-42",
            aggregateVersion: 7,
            payload: """{"orderId":"order-42"}""");

        Activity? previous = Activity.Current;
        Activity.Current = null;
        try
        {
            await publisher.PublishEnvelopeAsync(envelope, module, cancellationToken: ct);
        }
        finally
        {
            Activity.Current = previous;
        }

        await using IConnection verifyConn = await rabbitMq.CreateConnectionAsync(ct);
        await using IChannel verifyCh = await verifyConn.CreateChannelAsync(cancellationToken: ct);
        BasicGetResult? received = await PollUntilDeliveredAsync(verifyCh, queueName, TimeSpan.FromSeconds(5), ct);

        Assert.NotNull(received);
        Assert.Equal(DeliveryModes.Persistent, received.BasicProperties.DeliveryMode);
        Assert.Equal(eventId.ToString("D"), received.BasicProperties.MessageId);
        Assert.Equal(routingKey, received.BasicProperties.Type);
        Assert.Equal("corr-xyz", received.BasicProperties.CorrelationId);
        Assert.NotNull(received.BasicProperties.Headers);

        IDictionary<string, object?> headers = received.BasicProperties.Headers;
        Assert.Equal(SampleTraceParent, DecodeHeaderString(headers["traceparent"]));
        Assert.Equal("corr-xyz", DecodeHeaderString(headers["correlation_id"]));
        Assert.Equal("cause-abc", DecodeHeaderString(headers["causation_id"]));
        Assert.Equal(eventId.ToString("D"), DecodeHeaderString(headers["event_id"]));
        Assert.Equal(routingKey, DecodeHeaderString(headers["type"]));
        Assert.Equal(3, Convert.ToInt32(headers["version"], System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("order-42", DecodeHeaderString(headers["aggregate_id"]));
        Assert.Equal(7L, Convert.ToInt64(headers["aggregate_version"], System.Globalization.CultureInfo.InvariantCulture));

        await verifyCh.BasicAckAsync(received.DeliveryTag, multiple: false, ct);
    }

    [Fact]
    public async Task PublishEnvelopeAsync_WithMandatoryTrue_FailsOnUnroutableMessage_AndKeepsOutboxUnprocessed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"outbox_mtrue_{suffix}";
        string module = $"mod_{suffix}";

        await CreateOutboxSchemaAsync(schema, ct);
        Guid unroutableId = await InsertOutboxRowAsync(schema, $"{module}.unbound.event", ct);

        var options = new RabbitMqOptions
        {
            ConnectionString = rabbitMq.ConnectionString,
            Mandatory = true
        };

        await using var provider = new RabbitMqConnectionProvider(options, NullLogger<RabbitMqConnectionProvider>.Instance);
        var resolver = new DefaultRoutingKeyResolver();
        var initializer = new RabbitMqTopologyInitializer(provider, options, resolver, NullLogger<RabbitMqTopologyInitializer>.Instance);
        await initializer.DeclareModuleExchangeAsync(module, ct);

        await using var publisher = new RabbitMqEventPublisher(
            provider,
            options,
            resolver,
            new SystemTextJsonEnvelopeSerializer(),
            TimeProvider.System,
            NullLogger<RabbitMqEventPublisher>.Instance);

        await using var dataSource = NpgsqlDataSource.Create(postgres.AdminConnectionString);
        await using var connectionFactory = new NpgsqlConnectionFactory(dataSource);
        var registration = new OutboxSchemaRegistration(module, schema, connectionFactory);

        var processor = new OutboxBatchProcessor(
            publisher,
            new OutboxPublisherOptions { BatchSize = 10 },
            TimeProvider.System,
            NullLogger<OutboxBatchProcessor>.Instance);

        OutboxBatchResult result = await processor.ProcessBatchAsync(registration, ct);

        Assert.Equal(1, result.FetchedCount);
        Assert.Equal(0, result.PublishedCount);
        Assert.Equal(1, result.IndividualFailureCount);
        Assert.False(result.BrokerFailureOccurred);

        (DateTimeOffset? processedAt, string? error) = await ReadOutboxRowStatusAsync(schema, unroutableId, ct);
        Assert.Null(processedAt);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public async Task PublishEnvelopeAsync_WithMandatoryFalse_ConfirmsEvenWhenNoQueueIsBound()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string module = $"mod_{suffix}";

        var options = new RabbitMqOptions
        {
            ConnectionString = rabbitMq.ConnectionString,
            Mandatory = false
        };

        await using var provider = new RabbitMqConnectionProvider(options, NullLogger<RabbitMqConnectionProvider>.Instance);
        var resolver = new DefaultRoutingKeyResolver();
        var initializer = new RabbitMqTopologyInitializer(provider, options, resolver, NullLogger<RabbitMqTopologyInitializer>.Instance);
        await initializer.DeclareModuleExchangeAsync(module, ct);

        await using var publisher = new RabbitMqEventPublisher(
            provider,
            options,
            resolver,
            new SystemTextJsonEnvelopeSerializer(),
            TimeProvider.System,
            NullLogger<RabbitMqEventPublisher>.Instance);

        var envelope = IntegrationEventEnvelope.Create(
            Guid.CreateVersion7(),
            $"{module}.no-subscribers",
            1,
            TimeProvider.System.GetUtcNow(),
            "corr-1",
            null,
            SampleTraceParent,
            "agg-1",
            1,
            """{"ok":true}""");

        // Must complete cleanly without throwing when Mandatory == false.
        await publisher.PublishEnvelopeAsync(envelope, module, cancellationToken: ct);
    }

    [Fact]
    public async Task OutboxBatchProcessor_OnBrokerFailure_CommitsPreviouslyConfirmedRows_AndPreservesFailedRow()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"outbox_fail_{suffix}";
        string module = $"ord_{suffix}";

        await CreateOutboxSchemaAsync(schema, ct);
        Guid row1 = await InsertOutboxRowAsync(schema, $"{module}.first", ct, offsetMs: 0);
        Guid row2 = await InsertOutboxRowAsync(schema, $"{module}.second", ct, offsetMs: 10);
        Guid row3 = await InsertOutboxRowAsync(schema, $"{module}.third", ct, offsetMs: 20);

        var flakyEndpoint = new ScriptedPublishEndpoint(eventId =>
        {
            if (eventId == row2)
            {
                throw new BrokerNackException("Simulated broker NACK.");
            }
        });

        await using var dataSource = NpgsqlDataSource.Create(postgres.AdminConnectionString);
        await using var connectionFactory = new NpgsqlConnectionFactory(dataSource);
        var registration = new OutboxSchemaRegistration(module, schema, connectionFactory);

        var processor = new OutboxBatchProcessor(
            flakyEndpoint,
            new OutboxPublisherOptions { BatchSize = 10 },
            TimeProvider.System,
            NullLogger<OutboxBatchProcessor>.Instance);

        OutboxBatchResult firstRun = await processor.ProcessBatchAsync(registration, ct);

        Assert.Equal(3, firstRun.FetchedCount);
        Assert.Equal(1, firstRun.PublishedCount);
        Assert.True(firstRun.BrokerFailureOccurred);

        (DateTimeOffset? p1, string? e1) = await ReadOutboxRowStatusAsync(schema, row1, ct);
        (DateTimeOffset? p2, string? e2) = await ReadOutboxRowStatusAsync(schema, row2, ct);
        (DateTimeOffset? p3, string? e3) = await ReadOutboxRowStatusAsync(schema, row3, ct);

        Assert.NotNull(p1);
        Assert.Null(e1);
        Assert.Null(p2);
        Assert.Contains("NACK", e2, StringComparison.OrdinalIgnoreCase);
        Assert.Null(p3);
        Assert.Null(e3);

        // Next cycle after broker recovers publishes row2 and row3 cleanly.
        flakyEndpoint.ClearFailure();
        OutboxBatchResult recoveryRun = await processor.ProcessBatchAsync(registration, ct);
        Assert.Equal(2, recoveryRun.PublishedCount);
        Assert.False(recoveryRun.BrokerFailureOccurred);

        Assert.NotNull((await ReadOutboxRowStatusAsync(schema, row2, ct)).ProcessedAt);
        Assert.NotNull((await ReadOutboxRowStatusAsync(schema, row3, ct)).ProcessedAt);
    }

    [Fact]
    public async Task OutboxBatchProcessor_OnIndividualRowFailure_ContinuesPublishingHealthyRows()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"outbox_hol_{suffix}";
        string module = $"ord_{suffix}";

        await CreateOutboxSchemaAsync(schema, ct);
        Guid poisonRow = await InsertOutboxRowAsync(schema, $"{module}.unroutable", ct, offsetMs: 0);
        Guid healthyRow = await InsertOutboxRowAsync(schema, $"{module}.healthy", ct, offsetMs: 10);

        var endpoint = new ScriptedPublishEndpoint(eventId =>
        {
            if (eventId == poisonRow)
            {
                throw new UnroutableMessageException("orbit." + module, $"{module}.unroutable", "NO_ROUTE");
            }
        });

        await using var dataSource = NpgsqlDataSource.Create(postgres.AdminConnectionString);
        await using var connectionFactory = new NpgsqlConnectionFactory(dataSource);
        var registration = new OutboxSchemaRegistration(module, schema, connectionFactory);

        var processor = new OutboxBatchProcessor(
            endpoint,
            new OutboxPublisherOptions { BatchSize = 10 },
            TimeProvider.System,
            NullLogger<OutboxBatchProcessor>.Instance);

        OutboxBatchResult result = await processor.ProcessBatchAsync(registration, ct);

        Assert.Equal(2, result.FetchedCount);
        Assert.Equal(1, result.PublishedCount);
        Assert.Equal(1, result.IndividualFailureCount);
        Assert.False(result.BrokerFailureOccurred);

        (DateTimeOffset? poisonProcessed, string? poisonError) = await ReadOutboxRowStatusAsync(schema, poisonRow, ct);
        (DateTimeOffset? healthyProcessed, string? healthyError) = await ReadOutboxRowStatusAsync(schema, healthyRow, ct);

        Assert.Null(poisonProcessed);
        Assert.False(string.IsNullOrWhiteSpace(poisonError));
        Assert.NotNull(healthyProcessed);
        Assert.Null(healthyError);
    }

    [Fact]
    public async Task BrokerConfirmFollowedByDbCommitFailure_RedeliversWithIdenticalEventId_ForInboxIdempotency()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"outbox_commitfail_{suffix}";
        string module = $"ord_{suffix}";
        string queueName = $"pay_{suffix}.on-{module}";
        string routingKey = $"{module}.payment.requested";

        await CreateOutboxSchemaAsync(schema, ct);
        Guid eventId = await InsertOutboxRowAsync(schema, routingKey, ct);

        var options = new RabbitMqOptions
        {
            ConnectionString = rabbitMq.ConnectionString,
            Mandatory = true
        };

        await using var provider = new RabbitMqConnectionProvider(options, NullLogger<RabbitMqConnectionProvider>.Instance);
        var resolver = new DefaultRoutingKeyResolver();
        var initializer = new RabbitMqTopologyInitializer(provider, options, resolver, NullLogger<RabbitMqTopologyInitializer>.Instance);
        await initializer.InitializeAsync([module], [new ConsumerQueueTopology(module, queueName, [routingKey])], ct);

        await using var publisher = new RabbitMqEventPublisher(
            provider,
            options,
            resolver,
            new SystemTextJsonEnvelopeSerializer(),
            TimeProvider.System,
            NullLogger<RabbitMqEventPublisher>.Instance);

        await using var dataSource = NpgsqlDataSource.Create(postgres.AdminConnectionString);
        await using var realFactory = new NpgsqlConnectionFactory(dataSource);
        var failingCommitFactory = new CommitFailingConnectionFactory(realFactory);

        var processor = new OutboxBatchProcessor(
            publisher,
            new OutboxPublisherOptions { BatchSize = 10 },
            TimeProvider.System,
            NullLogger<OutboxBatchProcessor>.Instance);

        // Attempt 1: RabbitMQ confirms, then DB Commit throws!
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            processor.ProcessBatchAsync(new OutboxSchemaRegistration(module, schema, failingCommitFactory), ct));

        // Row is still unprocessed in PostgreSQL.
        Assert.Null((await ReadOutboxRowStatusAsync(schema, eventId, ct)).ProcessedAt);

        // Attempt 2: Recovery poll succeeds and commits processed_at.
        OutboxBatchResult recovery = await processor.ProcessBatchAsync(new OutboxSchemaRegistration(module, schema, realFactory), ct);
        Assert.Equal(1, recovery.PublishedCount);
        Assert.NotNull((await ReadOutboxRowStatusAsync(schema, eventId, ct)).ProcessedAt);

        // RabbitMQ received 2 at-least-once deliveries carrying the exact same EventId / MessageId.
        await using IConnection verifyConn = await rabbitMq.CreateConnectionAsync(ct);
        await using IChannel verifyCh = await verifyConn.CreateChannelAsync(cancellationToken: ct);

        BasicGetResult? firstDelivery = await PollUntilDeliveredAsync(verifyCh, queueName, TimeSpan.FromSeconds(5), ct);
        BasicGetResult? secondDelivery = await PollUntilDeliveredAsync(verifyCh, queueName, TimeSpan.FromSeconds(5), ct);

        Assert.NotNull(firstDelivery);
        Assert.NotNull(secondDelivery);
        Assert.Equal(eventId.ToString("D"), firstDelivery.BasicProperties.MessageId);
        Assert.Equal(eventId.ToString("D"), secondDelivery.BasicProperties.MessageId);
        Assert.Equal(
            DecodeHeaderString(firstDelivery.BasicProperties.Headers!["event_id"]),
            DecodeHeaderString(secondDelivery.BasicProperties.Headers!["event_id"]));

        await verifyCh.BasicAckAsync(firstDelivery.DeliveryTag, multiple: false, ct);
        await verifyCh.BasicAckAsync(secondDelivery.DeliveryTag, multiple: false, ct);
    }

    [Fact]
    public async Task PublishEnvelopeAsync_EmitsActivityAndMetrics_WhenListenersAreAttached()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string module = $"obs_{suffix}";
        string queueName = $"rpt_{suffix}.on-{module}";
        string routingKey = $"{module}.item.published";

        var options = new RabbitMqOptions { ConnectionString = rabbitMq.ConnectionString, Mandatory = true };
        await using var provider = new RabbitMqConnectionProvider(options, NullLogger<RabbitMqConnectionProvider>.Instance);
        var resolver = new DefaultRoutingKeyResolver();
        var initializer = new RabbitMqTopologyInitializer(provider, options, resolver, NullLogger<RabbitMqTopologyInitializer>.Instance);
        await initializer.InitializeAsync([module], [new ConsumerQueueTopology(module, queueName, [routingKey])], ct);

        await using var publisher = new RabbitMqEventPublisher(
            provider,
            options,
            resolver,
            new SystemTextJsonEnvelopeSerializer(),
            TimeProvider.System,
            NullLogger<RabbitMqEventPublisher>.Instance);

        List<Activity> capturedActivities = [];
        using var activityListener = new ActivityListener
        {
            ShouldListenTo = source => string.Equals(source.Name, MessagingTelemetry.ActivitySourceName, StringComparison.Ordinal),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => capturedActivities.Add(activity)
        };
        ActivitySource.AddActivityListener(activityListener);

        long publishedForModule = 0;
        using var meterListener = new MeterListener();
        meterListener.InstrumentPublished = (instrument, listener) =>
        {
            if (string.Equals(instrument.Meter.Name, MessagingTelemetry.MeterName, StringComparison.Ordinal))
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        meterListener.SetMeasurementEventCallback<long>((instrument, measurement, tags, _) =>
        {
            if (!string.Equals(instrument.Name, MessagingTelemetry.MessagesPublishedCounterName, StringComparison.Ordinal))
            {
                return;
            }

            foreach (KeyValuePair<string, object?> tag in tags)
            {
                if (tag.Key == "orbit.messaging.module" && Equals(tag.Value, module))
                {
                    Interlocked.Add(ref publishedForModule, measurement);
                }
            }
        });
        meterListener.Start();

        var envelope = IntegrationEventEnvelope.Create(
            Guid.CreateVersion7(),
            routingKey,
            1,
            TimeProvider.System.GetUtcNow(),
            "corr-obs",
            null,
            SampleTraceParent,
            "agg-obs",
            1,
            """{"secret":"must-not-be-in-tags"}""");

        await publisher.PublishEnvelopeAsync(envelope, module, cancellationToken: ct);

        Activity? publishActivity = capturedActivities.FirstOrDefault(a =>
            a.OperationName == "messaging.publish" &&
            Equals(a.GetTagItem("orbit.messaging.module"), module));

        Assert.NotNull(publishActivity);
        Assert.Equal(ActivityKind.Producer, publishActivity.Kind);
        Assert.Equal("0af7651916cd43dd8448eb211c80319c", publishActivity.TraceId.ToString());
        Assert.Equal(1, Interlocked.Read(ref publishedForModule));
    }

    [Fact]
    public async Task PublishAsync_TypedMessage_WrapsEnvelopePreservesEventIdAndDelivers()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string module = $"cat_{suffix}";
        string queueName = $"inv_{suffix}.on-{module}";
        string eventType = $"{module}.product-published";

        var options = new RabbitMqOptions { ConnectionString = rabbitMq.ConnectionString, Mandatory = true };
        await using var provider = new RabbitMqConnectionProvider(options, NullLogger<RabbitMqConnectionProvider>.Instance);
        var resolver = new DefaultRoutingKeyResolver();
        var serializer = new SystemTextJsonEnvelopeSerializer();
        var initializer = new RabbitMqTopologyInitializer(provider, options, resolver, NullLogger<RabbitMqTopologyInitializer>.Instance);
        await initializer.InitializeAsync([module], [new ConsumerQueueTopology(module, queueName, [eventType])], ct);

        await using var publisher = new RabbitMqEventPublisher(
            provider,
            options,
            resolver,
            serializer,
            TimeProvider.System,
            NullLogger<RabbitMqEventPublisher>.Instance);

        Guid expectedEventId = Guid.CreateVersion7();
        var context = new PublishContext(
            Module: module,
            AggregateId: "prod-101",
            AggregateVersion: 3,
            EventType: eventType,
            Version: 2,
            EventId: expectedEventId,
            CorrelationId: "corr-typed",
            CausationId: "cause-typed",
            TraceParent: SampleTraceParent);

        await publisher.PublishAsync(new SampleProductPublished("prod-101", "SKU-1"), context, ct);

        await using IConnection verifyConn = await rabbitMq.CreateConnectionAsync(ct);
        await using IChannel verifyCh = await verifyConn.CreateChannelAsync(cancellationToken: ct);
        BasicGetResult? delivered = await PollUntilDeliveredAsync(verifyCh, queueName, TimeSpan.FromSeconds(5), ct);

        Assert.NotNull(delivered);
        Assert.Equal(expectedEventId.ToString("D"), delivered.BasicProperties.MessageId);
        IntegrationEventEnvelope wireEnvelope = serializer.DeserializeEnvelope(delivered.Body);
        Assert.Equal(expectedEventId, wireEnvelope.EventId);
        Assert.Equal(eventType, wireEnvelope.Type);
        Assert.Equal(2, wireEnvelope.Version);
        Assert.Equal("prod-101", wireEnvelope.AggregateId);
        Assert.Contains("SKU-1", wireEnvelope.Payload, StringComparison.Ordinal);

        await verifyCh.BasicAckAsync(delivered.DeliveryTag, multiple: false, ct);
    }

    [Fact]
    public async Task OutboxBatchProcessor_WhenBrokerUnavailable_KeepsRowUnprocessedAndTriggersSchemaBackoff()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string failingSchema = $"outbox_down_{suffix}";
        string healthySchema = $"outbox_up_{suffix}";
        string failingModule = $"down_{suffix}";
        string healthyModule = $"up_{suffix}";

        await CreateOutboxSchemaAsync(failingSchema, ct);
        await CreateOutboxSchemaAsync(healthySchema, ct);
        Guid downRow = await InsertOutboxRowAsync(failingSchema, $"{failingModule}.ev", ct);
        Guid upRow = await InsertOutboxRowAsync(healthySchema, $"{healthyModule}.ev", ct);

        var fakeClock = new AdjustableTimeProvider(new DateTimeOffset(2026, 11, 25, 15, 0, 0, TimeSpan.Zero));
        int failingAttempts = 0;

        var routerEndpoint = new ModuleAwareScriptedPublishEndpoint((module, _) =>
        {
            if (string.Equals(module, failingModule, StringComparison.Ordinal))
            {
                failingAttempts++;
                if (failingAttempts == 1)
                {
                    throw new BrokerUnavailableException("Broker temporarily unreachable.");
                }
            }
        });

        await using var dataSource = NpgsqlDataSource.Create(postgres.AdminConnectionString);
        await using var connectionFactory = new NpgsqlConnectionFactory(dataSource);

        var workerOptions = new OutboxPublisherOptions
        {
            BatchSize = 10,
            InitialBackoff = TimeSpan.FromSeconds(5),
            MaxBackoff = TimeSpan.FromSeconds(30),
            BackoffJitterFactor = 0.0
        };

        var processor = new OutboxBatchProcessor(routerEndpoint, workerOptions, fakeClock, NullLogger<OutboxBatchProcessor>.Instance);
        using var worker = new OutboxPublisherWorker(
            [
                new OutboxSchemaRegistration(failingModule, failingSchema, connectionFactory),
                new OutboxSchemaRegistration(healthyModule, healthySchema, connectionFactory)
            ],
            processor,
            workerOptions,
            fakeClock,
            NullLogger<OutboxPublisherWorker>.Instance);

        // Sweep 1: failingSchema hits broker error and enters 5s backoff; healthySchema STILL publishes immediately!
        await worker.PollOnceAsync(ct);
        Assert.Equal(1, failingAttempts);
        Assert.Null((await ReadOutboxRowStatusAsync(failingSchema, downRow, ct)).ProcessedAt);
        Assert.NotNull((await ReadOutboxRowStatusAsync(healthySchema, upRow, ct)).ProcessedAt);

        // Sweep 2 at +2s: failingSchema is skipped cleanly (in backoff, no DB lock / no publish attempt).
        fakeClock.Advance(TimeSpan.FromSeconds(2));
        await worker.PollOnceAsync(ct);
        Assert.Equal(1, failingAttempts);

        // Sweep 3 at +5s: backoff expired -> failingSchema retries, succeeds, and resets backoff.
        fakeClock.Advance(TimeSpan.FromSeconds(3));
        await worker.PollOnceAsync(ct);
        Assert.Equal(2, failingAttempts);
        Assert.NotNull((await ReadOutboxRowStatusAsync(failingSchema, downRow, ct)).ProcessedAt);
    }

    [Fact]
    public async Task PermanentlyFailingRow_DefersViaNextAttemptAt_QuarantinesAtMaxAttempts_AndDoesNotBlockHealthyRows()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"outbox_retry_{suffix}";
        string module = $"ord_{suffix}";

        await CreateOutboxSchemaAsync(schema, ct);
        Guid poisonRow = await InsertOutboxRowAsync(schema, $"{module}.poison.event", ct, offsetMs: 0);

        var t0 = new DateTimeOffset(2026, 11, 25, 16, 0, 0, TimeSpan.Zero);
        var fakeClock = new AdjustableTimeProvider(t0);

        int poisonAttempts = 0;
        int healthyAttempts = 0;
        var endpoint = new ModuleAwareScriptedPublishEndpoint((_, eventId) =>
        {
            if (eventId == poisonRow)
            {
                poisonAttempts++;
                throw new UnroutableMessageException("orbit." + module, $"{module}.poison.event", "NO_ROUTE");
            }

            healthyAttempts++;
        });

        long quarantinedMetricCount = 0;
        using var meterListener = new MeterListener();
        meterListener.InstrumentPublished = (instrument, listener) =>
        {
            if (string.Equals(instrument.Meter.Name, MessagingTelemetry.MeterName, StringComparison.Ordinal))
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        meterListener.SetMeasurementEventCallback<long>((instrument, measurement, tags, _) =>
        {
            if (!string.Equals(instrument.Name, MessagingTelemetry.OutboxRowsQuarantinedCounterName, StringComparison.Ordinal))
            {
                return;
            }

            foreach (KeyValuePair<string, object?> tag in tags)
            {
                if (tag.Key == "orbit.messaging.module" && Equals(tag.Value, module))
                {
                    Interlocked.Add(ref quarantinedMetricCount, measurement);
                }
            }
        });
        meterListener.Start();

        await using var dataSource = NpgsqlDataSource.Create(postgres.AdminConnectionString);
        await using var connectionFactory = new NpgsqlConnectionFactory(dataSource);
        var registration = new OutboxSchemaRegistration(module, schema, connectionFactory);

        var workerOptions = new OutboxPublisherOptions
        {
            BatchSize = 10,
            MaxRowAttempts = 3,
            RowRetryInitialDelay = TimeSpan.FromSeconds(5),
            RowRetryMaxDelay = TimeSpan.FromSeconds(30),
            BackoffJitterFactor = 0.0
        };

        var processor = new OutboxBatchProcessor(endpoint, workerOptions, fakeClock, NullLogger<OutboxBatchProcessor>.Instance);
        using var worker = new OutboxPublisherWorker(
            [registration],
            processor,
            workerOptions,
            fakeClock,
            NullLogger<OutboxPublisherWorker>.Instance);

        // Attempt 1 at t0: fails -> attempt_count=1, next_attempt_at=t0+5s, not quarantined.
        await worker.PollOnceAsync(ct);
        Assert.Equal(1, poisonAttempts);
        OutboxRetryState state1 = await ReadOutboxRetryStateAsync(schema, poisonRow, ct);
        Assert.Null(state1.ProcessedAt);
        Assert.Equal(1, state1.AttemptCount);
        Assert.Equal(t0.AddSeconds(5), state1.NextAttemptAt);
        Assert.Null(state1.QuarantinedAt);
        Assert.Contains("UnroutableMessageException", state1.Error, StringComparison.Ordinal);

        // At t0+1s: poison row is deferred (NOT re-polled 4x/sec!), while a newly inserted healthy row publishes immediately!
        fakeClock.Advance(TimeSpan.FromSeconds(1));
        Guid healthyRow = await InsertOutboxRowAsync(schema, $"{module}.healthy.event", ct, offsetMs: 100);
        await worker.PollOnceAsync(ct);
        Assert.Equal(1, poisonAttempts);
        Assert.Equal(1, healthyAttempts);
        Assert.NotNull((await ReadOutboxRetryStateAsync(schema, healthyRow, ct)).ProcessedAt);

        // Attempt 2 at t0+5s: due again, fails -> attempt_count=2, next_attempt_at=t0+15s (5s * 2^1 = 10s).
        fakeClock.Advance(TimeSpan.FromSeconds(4));
        await worker.PollOnceAsync(ct);
        Assert.Equal(2, poisonAttempts);
        OutboxRetryState state2 = await ReadOutboxRetryStateAsync(schema, poisonRow, ct);
        Assert.Equal(2, state2.AttemptCount);
        Assert.Equal(t0.AddSeconds(15), state2.NextAttemptAt);
        Assert.Null(state2.QuarantinedAt);

        // At t0+14s: still deferred.
        fakeClock.Advance(TimeSpan.FromSeconds(9));
        await worker.PollOnceAsync(ct);
        Assert.Equal(2, poisonAttempts);

        // Attempt 3 at t0+15s: reaches MaxRowAttempts (3) -> quarantined!
        fakeClock.Advance(TimeSpan.FromSeconds(1));
        OutboxBatchResult finalResult = await processor.ProcessBatchAsync(registration, ct);
        Assert.Equal(3, poisonAttempts);
        Assert.Equal(1, finalResult.FetchedCount);
        Assert.Equal(0, finalResult.PublishedCount);
        Assert.Equal(1, finalResult.IndividualFailureCount);
        Assert.Equal(1, finalResult.QuarantinedCount);
        Assert.Equal(1, Interlocked.Read(ref quarantinedMetricCount));

        OutboxRetryState state3 = await ReadOutboxRetryStateAsync(schema, poisonRow, ct);
        Assert.Null(state3.ProcessedAt);
        Assert.Equal(3, state3.AttemptCount);
        Assert.Null(state3.NextAttemptAt);
        Assert.Equal(t0.AddSeconds(15), state3.QuarantinedAt);

        // Even 1 hour later, quarantined row is never polled again.
        fakeClock.Advance(TimeSpan.FromHours(1));
        OutboxBatchResult afterQuarantine = await processor.ProcessBatchAsync(registration, ct);
        Assert.Equal(0, afterQuarantine.FetchedCount);
        Assert.Equal(3, poisonAttempts);
    }

    private sealed record SampleProductPublished(string ProductId, string Sku);

    private sealed class AdjustableTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtc;

        public void Advance(TimeSpan delta) => _utcNow += delta;

        public override DateTimeOffset GetUtcNow() => _utcNow;
    }

    private sealed class ModuleAwareScriptedPublishEndpoint(Action<string, Guid> onPublish) : IPublishEndpoint
    {
        public Task PublishAsync<TMessage>(TMessage message, PublishContext context, CancellationToken cancellationToken)
            where TMessage : class =>
            Task.CompletedTask;

        public Task PublishEnvelopeAsync(
            IntegrationEventEnvelope envelope,
            string moduleName,
            string? routingKey = null,
            CancellationToken cancellationToken = default)
        {
            onPublish(moduleName, envelope.EventId);
            return Task.CompletedTask;
        }
    }

    private async Task CreateOutboxSchemaAsync(string schema, CancellationToken cancellationToken)
    {
        await using NpgsqlConnection conn = await postgres.OpenAdminConnectionAsync(cancellationToken);
        string sql = $"""
            CREATE SCHEMA "{schema}";
            CREATE TABLE "{schema}".outbox_messages (
                event_id uuid PRIMARY KEY,
                type varchar(256) NOT NULL,
                version integer NOT NULL,
                occurred_at timestamptz NOT NULL,
                correlation_id varchar(128) NULL,
                causation_id varchar(128) NULL,
                trace_parent varchar(128) NULL,
                aggregate_id varchar(128) NOT NULL,
                aggregate_version bigint NOT NULL,
                payload jsonb NOT NULL,
                processed_at timestamptz NULL,
                error text NULL,
                attempt_count integer NOT NULL DEFAULT 0,
                next_attempt_at timestamptz NULL,
                quarantined_at timestamptz NULL
            );
            CREATE INDEX ix_outbox_messages_unprocessed
                ON "{schema}".outbox_messages (occurred_at, event_id)
                WHERE processed_at IS NULL AND quarantined_at IS NULL;
            """;

        await conn.ExecuteAsync(new CommandDefinition(sql, cancellationToken: cancellationToken));
    }

    private async Task<Guid> InsertOutboxRowAsync(
        string schema,
        string type,
        CancellationToken cancellationToken,
        int offsetMs = 0)
    {
        Guid eventId = Guid.CreateVersion7();
        DateTimeOffset occurredAt = TimeProvider.System.GetUtcNow().AddMilliseconds(offsetMs);

        await using NpgsqlConnection conn = await postgres.OpenAdminConnectionAsync(cancellationToken);
        string sql = $"""
            INSERT INTO "{schema}".outbox_messages
                (event_id, type, version, occurred_at, correlation_id, causation_id, trace_parent, aggregate_id, aggregate_version, payload)
            VALUES
                (@EventId, @Type, 1, @OccurredAt, 'corr-1', 'cause-1', @TraceParent, 'agg-1', 1, CAST(@Payload AS jsonb));
            """;

        await conn.ExecuteAsync(new CommandDefinition(
            sql,
            new
            {
                EventId = eventId,
                Type = type,
                OccurredAt = occurredAt,
                TraceParent = SampleTraceParent,
                Payload = """{"hello":"world"}"""
            },
            cancellationToken: cancellationToken));

        return eventId;
    }

    private async Task<(DateTimeOffset? ProcessedAt, string? Error)> ReadOutboxRowStatusAsync(
        string schema,
        Guid eventId,
        CancellationToken cancellationToken)
    {
        await using NpgsqlConnection conn = await postgres.OpenAdminConnectionAsync(cancellationToken);
        var row = await conn.QuerySingleAsync<(DateTimeOffset? ProcessedAt, string? Error)>(
            new CommandDefinition(
                $"""SELECT processed_at AS ProcessedAt, error AS Error FROM "{schema}".outbox_messages WHERE event_id = @EventId;""",
                new { EventId = eventId },
                cancellationToken: cancellationToken));

        return row;
    }

    private sealed class OutboxRetryState
    {
        public DateTimeOffset? ProcessedAt { get; init; }

        public string? Error { get; init; }

        public int AttemptCount { get; init; }

        public DateTimeOffset? NextAttemptAt { get; init; }

        public DateTimeOffset? QuarantinedAt { get; init; }
    }

    private async Task<OutboxRetryState> ReadOutboxRetryStateAsync(
        string schema,
        Guid eventId,
        CancellationToken cancellationToken)
    {
        await using NpgsqlConnection conn = await postgres.OpenAdminConnectionAsync(cancellationToken);
        return await conn.QuerySingleAsync<OutboxRetryState>(
            new CommandDefinition(
                $"""
                SELECT processed_at AS ProcessedAt,
                       error AS Error,
                       attempt_count AS AttemptCount,
                       next_attempt_at AS NextAttemptAt,
                       quarantined_at AS QuarantinedAt
                FROM "{schema}".outbox_messages
                WHERE event_id = @EventId;
                """,
                new { EventId = eventId },
                cancellationToken: cancellationToken));
    }

    private static string? DecodeHeaderString(object? value) => value switch
    {
        byte[] bytes => Encoding.UTF8.GetString(bytes),
        string s => s,
        _ => value?.ToString()
    };

    private static async Task<BasicGetResult?> PollUntilDeliveredAsync(
        IChannel channel,
        string queueName,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        DateTimeOffset deadline = TimeProvider.System.GetUtcNow() + timeout;
        while (TimeProvider.System.GetUtcNow() < deadline)
        {
            BasicGetResult? result = await channel.BasicGetAsync(queueName, autoAck: false, cancellationToken);
            if (result is not null)
            {
                return result;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken);
        }

        return null;
    }

    private sealed class ScriptedPublishEndpoint(Action<Guid> onPublish) : IPublishEndpoint
    {
        private Action<Guid>? _onPublish = onPublish;

        public void ClearFailure() => _onPublish = null;

        public Task PublishAsync<TMessage>(TMessage message, PublishContext context, CancellationToken cancellationToken)
            where TMessage : class =>
            Task.CompletedTask;

        public Task PublishEnvelopeAsync(
            IntegrationEventEnvelope envelope,
            string moduleName,
            string? routingKey = null,
            CancellationToken cancellationToken = default)
        {
            _onPublish?.Invoke(envelope.EventId);
            return Task.CompletedTask;
        }
    }

    private sealed class CommitFailingConnectionFactory(IDbConnectionFactory inner) : IDbConnectionFactory
    {
        public ValueTask<DbConnection> OpenReadConnectionAsync(CancellationToken cancellationToken) =>
            inner.OpenReadConnectionAsync(cancellationToken);

        public async ValueTask<DbConnection> OpenWriteConnectionAsync(CancellationToken cancellationToken)
        {
            DbConnection conn = await inner.OpenWriteConnectionAsync(cancellationToken).ConfigureAwait(false);
            return new CommitFailingDbConnection(conn);
        }
    }

    private sealed class CommitFailingDbConnection(DbConnection inner) : DbConnection
    {
        [AllowNull]
        public override string ConnectionString
        {
            get => inner.ConnectionString;
            set => inner.ConnectionString = value ?? string.Empty;
        }

        public override string Database => inner.Database;

        public override string DataSource => inner.DataSource;

        public override string ServerVersion => inner.ServerVersion;

        public override System.Data.ConnectionState State => inner.State;

        public override void ChangeDatabase(string databaseName) => inner.ChangeDatabase(databaseName);

        public override void Close() => inner.Close();

        public override void Open() => inner.Open();

        public override Task OpenAsync(CancellationToken cancellationToken) => inner.OpenAsync(cancellationToken);

        protected override DbTransaction BeginDbTransaction(System.Data.IsolationLevel isolationLevel) =>
            new CommitFailingDbTransaction(this, inner.BeginTransaction(isolationLevel));

        protected override async ValueTask<DbTransaction> BeginDbTransactionAsync(
            System.Data.IsolationLevel isolationLevel,
            CancellationToken cancellationToken)
        {
            DbTransaction tx = await inner.BeginTransactionAsync(isolationLevel, cancellationToken).ConfigureAwait(false);
            return new CommitFailingDbTransaction(this, tx);
        }

        protected override DbCommand CreateDbCommand()
        {
            DbCommand cmd = inner.CreateCommand();
            return new UnwrappingTransactionDbCommand(cmd);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            await inner.DisposeAsync().ConfigureAwait(false);
            await base.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class CommitFailingDbTransaction(DbConnection connection, DbTransaction inner) : DbTransaction
    {
        internal DbTransaction Inner => inner;

        public override System.Data.IsolationLevel IsolationLevel => inner.IsolationLevel;

        protected override DbConnection DbConnection => connection;

        public override void Commit() => throw new InvalidOperationException("Simulated DB commit failure after RabbitMQ confirm.");

        public override Task CommitAsync(CancellationToken cancellationToken = default) =>
            Task.FromException(new InvalidOperationException("Simulated DB commit failure after RabbitMQ confirm."));

        public override void Rollback() => inner.Rollback();

        public override Task RollbackAsync(CancellationToken cancellationToken = default) =>
            inner.RollbackAsync(cancellationToken);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            await inner.DisposeAsync().ConfigureAwait(false);
            await base.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class UnwrappingTransactionDbCommand(DbCommand inner) : DbCommand
    {
        [AllowNull]
        public override string CommandText { get => inner.CommandText; set => inner.CommandText = value ?? string.Empty; }

        public override int CommandTimeout { get => inner.CommandTimeout; set => inner.CommandTimeout = value; }

        public override System.Data.CommandType CommandType { get => inner.CommandType; set => inner.CommandType = value; }

        public override bool DesignTimeVisible { get => inner.DesignTimeVisible; set => inner.DesignTimeVisible = value; }

        public override System.Data.UpdateRowSource UpdatedRowSource { get => inner.UpdatedRowSource; set => inner.UpdatedRowSource = value; }

        protected override DbConnection? DbConnection { get => inner.Connection; set => inner.Connection = value; }

        protected override DbParameterCollection DbParameterCollection => inner.Parameters;

        protected override DbTransaction? DbTransaction
        {
            get => inner.Transaction;
            set => inner.Transaction = value is CommitFailingDbTransaction wrapped ? wrapped.Inner : value;
        }

        public override void Cancel() => inner.Cancel();

        public override int ExecuteNonQuery() => inner.ExecuteNonQuery();

        public override Task<int> ExecuteNonQueryAsync(CancellationToken cancellationToken) =>
            inner.ExecuteNonQueryAsync(cancellationToken);

        public override object? ExecuteScalar() => inner.ExecuteScalar();

        public override Task<object?> ExecuteScalarAsync(CancellationToken cancellationToken) =>
            inner.ExecuteScalarAsync(cancellationToken);

        public override void Prepare() => inner.Prepare();

        protected override DbParameter CreateDbParameter() => inner.CreateParameter();

        protected override DbDataReader ExecuteDbDataReader(System.Data.CommandBehavior behavior) =>
            inner.ExecuteReader(behavior);

        protected override Task<DbDataReader> ExecuteDbDataReaderAsync(
            System.Data.CommandBehavior behavior,
            CancellationToken cancellationToken) =>
            inner.ExecuteReaderAsync(behavior, cancellationToken);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            await inner.DisposeAsync().ConfigureAwait(false);
            await base.DisposeAsync().ConfigureAwait(false);
        }
    }
}
