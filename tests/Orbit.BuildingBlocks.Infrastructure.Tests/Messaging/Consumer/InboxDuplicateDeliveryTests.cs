using System.Diagnostics.Metrics;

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
public sealed class InboxDuplicateDeliveryTests(PostgresFixture postgres, RabbitMqFixture rabbitMq)
{
    [Fact]
    public async Task SequentialDuplicateEventId_ExecutesHandlerStrictlyOnceAndAcksBothDeliveries()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"dup_seq_{suffix}";
        string producerModule = $"ord_{suffix}";
        string consumerModule = $"inv_{suffix}";
        string queueName = $"{consumerModule}.on-{producerModule}";
        string eventType = $"ordering.order-placed-{suffix}";

        await ConsumerTestHelper.CreateConsumerSchemaAsync(postgres.AdminConnectionString, schema, ct);

        var rabbitOptions = new RabbitMqOptions { ConnectionString = rabbitMq.ConnectionString, Mandatory = true };
        await using var connectionProvider = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        await ConsumerTestHelper.DeclareFastTopologyAsync(connectionProvider, producerModule, queueName, [eventType], ConsumerTestHelper.FastRetryStages, ct);

        long duplicateMetricCount = 0;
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
            if (instrument.Name != MessagingConsumerTelemetry.MessagesDuplicatesCounterName)
            {
                return;
            }

            foreach (KeyValuePair<string, object?> tag in tags)
            {
                if (tag.Key == "orbit.messaging.queue" && string.Equals(tag.Value?.ToString(), queueName, StringComparison.Ordinal))
                {
                    Interlocked.Add(ref duplicateMetricCount, measurement);
                    break;
                }
            }
        });
        meterListener.Start();

        int handlerInvocations = 0;
        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>(eventType, version: 1);

        await using ServiceProvider services = ConsumerTestHelper.BuildEfConsumerServices(
            postgres.AdminConnectionString,
            schema,
            sc => sc.AddScoped<IIntegrationEventHandler<TestOrderGroupPlacedEvent>>(sp =>
                new CountingEfHandler(sp.GetRequiredService<ConsumerTestDbContext>(), TimeProvider.System, () => Interlocked.Increment(ref handlerInvocations))));

        var queueRegistration = ConsumerQueueRegistration.ForEfCore<ConsumerTestDbContext>(queueName, consumerModule, schema, producerModule, [eventType]);
        await using var host = new RabbitMqConsumerHost(
            connectionProvider,
            rabbitOptions,
            new RabbitMqConsumerOptions { RetryStages = ConsumerTestHelper.FastRetryStages },
            [queueRegistration],
            registry,
            services.GetRequiredService<IServiceScopeFactory>(),
            new SystemTextJsonEnvelopeSerializer(),
            TimeProvider.System,
            NullLogger<RabbitMqConsumerHost>.Instance);

        await host.StartAsync(ct);
        await host.WaitUntilReadyAsync(ct);

        await using var publisher = ConsumerTestHelper.CreatePublisher(connectionProvider, rabbitOptions);
        IntegrationEventEnvelope envelope = IntegrationEventEnvelope.Create(
            Guid.CreateVersion7(),
            eventType,
            1,
            TimeProvider.System.GetUtcNow(),
            "corr-dup",
            null,
            null,
            Guid.CreateVersion7().ToString("D"),
            1,
            $$"""{"orderGroupId":"{{Guid.CreateVersion7()}}","totalAmount":99.00}""");

        // Publish exact same EventId twice.
        await publisher.PublishEnvelopeAsync(envelope, producerModule, eventType, ct);
        await publisher.PublishEnvelopeAsync(envelope, producerModule, eventType, ct);

        bool duplicateObserved = await ConsumerTestHelper.WaitUntilAsync(
            () => Task.FromResult(Volatile.Read(ref duplicateMetricCount) >= 1),
            TimeSpan.FromSeconds(10),
            ct);
        Assert.True(duplicateObserved);

        await host.StopAsync(ct);

        Assert.Equal(1, Volatile.Read(ref handlerInvocations));
        Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "inbox_messages", ct));
        Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "consumed_orders", ct));

        // Verify both deliveries were acked (queue empty).
        await using IChannel inspect = await connectionProvider.CreateChannelAsync(ct);
        Assert.Null(await inspect.BasicGetAsync(queueName, autoAck: false, cancellationToken: ct));
    }

    [Fact]
    public async Task ConcurrentDuplicateDeliveries_AcrossTwoSeparateHosts_CommitStrictlyOneBusinessOperation()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"dup_conc_{suffix}";
        string producerModule = $"ord_{suffix}";
        string consumerModule = $"inv_{suffix}";
        string queueName = $"{consumerModule}.on-{producerModule}";
        string eventType = $"ordering.order-placed-{suffix}";

        await ConsumerTestHelper.CreateConsumerSchemaAsync(postgres.AdminConnectionString, schema, ct);

        var rabbitOptions = new RabbitMqOptions { ConnectionString = rabbitMq.ConnectionString, Mandatory = true };
        await using var provider1 = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        await using var provider2 = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        await ConsumerTestHelper.DeclareFastTopologyAsync(provider1, producerModule, queueName, [eventType], ConsumerTestHelper.FastRetryStages, ct);

        int handlerInvocations = 0;
        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>(eventType, version: 1);

        await using ServiceProvider services1 = ConsumerTestHelper.BuildEfConsumerServices(
            postgres.AdminConnectionString,
            schema,
            sc => sc.AddScoped<IIntegrationEventHandler<TestOrderGroupPlacedEvent>>(sp =>
                new SlowCountingEfHandler(sp.GetRequiredService<ConsumerTestDbContext>(), TimeProvider.System, () => Interlocked.Increment(ref handlerInvocations))));

        await using ServiceProvider services2 = ConsumerTestHelper.BuildEfConsumerServices(
            postgres.AdminConnectionString,
            schema,
            sc => sc.AddScoped<IIntegrationEventHandler<TestOrderGroupPlacedEvent>>(sp =>
                new SlowCountingEfHandler(sp.GetRequiredService<ConsumerTestDbContext>(), TimeProvider.System, () => Interlocked.Increment(ref handlerInvocations))));

        var queueRegistration = ConsumerQueueRegistration.ForEfCore<ConsumerTestDbContext>(queueName, consumerModule, schema, producerModule, [eventType]);
        var consumerOptions = new RabbitMqConsumerOptions { PrefetchCount = 4, MaxConcurrency = 4, RetryStages = ConsumerTestHelper.FastRetryStages };

        await using var host1 = new RabbitMqConsumerHost(
            provider1, rabbitOptions, consumerOptions, [queueRegistration], registry,
            services1.GetRequiredService<IServiceScopeFactory>(), new SystemTextJsonEnvelopeSerializer(), TimeProvider.System, NullLogger<RabbitMqConsumerHost>.Instance);
        await using var host2 = new RabbitMqConsumerHost(
            provider2, rabbitOptions, consumerOptions, [queueRegistration], registry,
            services2.GetRequiredService<IServiceScopeFactory>(), new SystemTextJsonEnvelopeSerializer(), TimeProvider.System, NullLogger<RabbitMqConsumerHost>.Instance);

        await host1.StartAsync(ct);
        await host2.StartAsync(ct);
        await host1.WaitUntilReadyAsync(ct);
        await host2.WaitUntilReadyAsync(ct);

        await using var publisher = ConsumerTestHelper.CreatePublisher(provider1, rabbitOptions);
        Guid sharedEventId = Guid.CreateVersion7();
        IntegrationEventEnvelope envelope = IntegrationEventEnvelope.Create(
            sharedEventId,
            eventType,
            1,
            TimeProvider.System.GetUtcNow(),
            "corr-conc",
            null,
            null,
            Guid.CreateVersion7().ToString("D"),
            1,
            $$"""{"orderGroupId":"{{Guid.CreateVersion7()}}","totalAmount":310.00}""");

        // Publish 6 concurrent copies of the exact same EventId.
        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => publisher.PublishEnvelopeAsync(envelope, producerModule, eventType, ct)));

        bool settled = await ConsumerTestHelper.WaitUntilAsync(async () =>
        {
            await using IChannel ch = await provider1.CreateChannelAsync(ct);
            QueueDeclareOk ok = await ch.QueueDeclarePassiveAsync(queueName, ct);
            int rows = await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "consumed_orders", ct);
            return ok.MessageCount == 0 && rows == 1;
        }, TimeSpan.FromSeconds(10), ct);

        Assert.True(settled);
        await host1.StopAsync(ct);
        await host2.StopAsync(ct);

        Assert.Equal(1, Volatile.Read(ref handlerInvocations));
        Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "inbox_messages", ct));
        Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "consumed_orders", ct));
    }

    [Fact]
    public async Task CompetingInboxTransactionRollback_AllowsSubsequentDeliveryToProcessSuccessfully()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"dup_rb_{suffix}";
        string producerModule = $"ord_{suffix}";
        string consumerModule = $"inv_{suffix}";
        string queueName = $"{consumerModule}.on-{producerModule}";
        string eventType = $"ordering.order-placed-{suffix}";

        await ConsumerTestHelper.CreateConsumerSchemaAsync(postgres.AdminConnectionString, schema, ct);

        var rabbitOptions = new RabbitMqOptions { ConnectionString = rabbitMq.ConnectionString, Mandatory = true };
        await using var connectionProvider = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        await ConsumerTestHelper.DeclareFastTopologyAsync(connectionProvider, producerModule, queueName, [eventType], ConsumerTestHelper.FastRetryStages, ct);

        Guid eventId = Guid.CreateVersion7();

        // Start a competing DB transaction that inserts event_id and holds the unique-index lock until rolled back.
        await using var blockerConn = new NpgsqlConnection(postgres.AdminConnectionString);
        await blockerConn.OpenAsync(ct);
        await using NpgsqlTransaction blockerTx = await blockerConn.BeginTransactionAsync(ct);
        await blockerConn.ExecuteAsync(new CommandDefinition(
            $$"""
            INSERT INTO "{{schema}}".inbox_messages (
                event_id, type, version, occurred_at, aggregate_id, aggregate_version, payload, processed_at)
            VALUES (@EventId, @Type, 1, @OccurredAt, 'agg-1', 1, '{}'::jsonb, @OccurredAt);
            """,
            new { EventId = eventId, Type = eventType, OccurredAt = TimeProvider.System.GetUtcNow() },
            transaction: blockerTx,
            cancellationToken: ct));

        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>(eventType, version: 1);

        int handlerInvocations = 0;
        await using ServiceProvider services = ConsumerTestHelper.BuildEfConsumerServices(
            postgres.AdminConnectionString,
            schema,
            sc => sc.AddScoped<IIntegrationEventHandler<TestOrderGroupPlacedEvent>>(sp =>
                new CountingEfHandler(sp.GetRequiredService<ConsumerTestDbContext>(), TimeProvider.System, () => Interlocked.Increment(ref handlerInvocations))));

        var queueRegistration = ConsumerQueueRegistration.ForEfCore<ConsumerTestDbContext>(queueName, consumerModule, schema, producerModule, [eventType]);
        await using var host = new RabbitMqConsumerHost(
            connectionProvider, rabbitOptions, new RabbitMqConsumerOptions { RetryStages = ConsumerTestHelper.FastRetryStages },
            [queueRegistration], registry, services.GetRequiredService<IServiceScopeFactory>(),
            new SystemTextJsonEnvelopeSerializer(), TimeProvider.System, NullLogger<RabbitMqConsumerHost>.Instance);

        await host.StartAsync(ct);
        await host.WaitUntilReadyAsync(ct);

        await using var publisher = ConsumerTestHelper.CreatePublisher(connectionProvider, rabbitOptions);
        IntegrationEventEnvelope envelope = IntegrationEventEnvelope.Create(
            eventId, eventType, 1, TimeProvider.System.GetUtcNow(), null, null, null,
            Guid.CreateVersion7().ToString("D"), 1, $$"""{"orderGroupId":"{{Guid.CreateVersion7()}}","totalAmount":55.00}""");

        await publisher.PublishEnvelopeAsync(envelope, producerModule, eventType, ct);

        // Give consumer time to hit the unique-index lock, then roll back competing transaction.
        await Task.Delay(250, ct);
        Assert.Equal(0, Volatile.Read(ref handlerInvocations));

        await blockerTx.RollbackAsync(ct);

        bool committed = await ConsumerTestHelper.WaitUntilAsync(
            async () => await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "consumed_orders", ct) == 1,
            TimeSpan.FromSeconds(10),
            ct);

        Assert.True(committed);
        await host.StopAsync(ct);

        Assert.Equal(1, Volatile.Read(ref handlerInvocations));
        Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "inbox_messages", ct));
        Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "consumed_orders", ct));
    }

    [Fact]
    public async Task DatabaseCommitSucceeds_ButAckFails_RedeliverySkipsDuplicateBusinessEffects()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"dup_ackfail_{suffix}";
        string producerModule = $"ord_{suffix}";
        string consumerModule = $"inv_{suffix}";
        string queueName = $"{consumerModule}.on-{producerModule}";
        string eventType = $"ordering.order-placed-{suffix}";

        await ConsumerTestHelper.CreateConsumerSchemaAsync(postgres.AdminConnectionString, schema, ct);

        var rabbitOptions = new RabbitMqOptions { ConnectionString = rabbitMq.ConnectionString, Mandatory = true };
        await using var baseProvider = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        await ConsumerTestHelper.DeclareFastTopologyAsync(baseProvider, producerModule, queueName, [eventType], ConsumerTestHelper.FastRetryStages, ct);

        // Simulate channel closure right after DB commit so the first ACK fails and RabbitMQ redelivers!
        long processedConsumedCount = 0;
        long ackFailureCount = 0;
        long businessFailedCount = 0;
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
            bool matchingQueue = false;
            string? outcome = null;
            foreach (KeyValuePair<string, object?> tag in tags)
            {
                if (tag.Key == "orbit.messaging.queue" && string.Equals(tag.Value?.ToString(), queueName, StringComparison.Ordinal))
                {
                    matchingQueue = true;
                }
                else if (tag.Key == "orbit.messaging.outcome")
                {
                    outcome = tag.Value?.ToString();
                }
            }

            if (!matchingQueue)
            {
                return;
            }

            if (instrument.Name == MessagingConsumerTelemetry.MessagesConsumedCounterName && outcome == "processed")
            {
                Interlocked.Add(ref processedConsumedCount, measurement);
            }
            else if (instrument.Name == MessagingConsumerTelemetry.AckFailuresCounterName)
            {
                Interlocked.Add(ref ackFailureCount, measurement);
            }
            else if (instrument.Name == MessagingConsumerTelemetry.MessagesFailedCounterName)
            {
                Interlocked.Add(ref businessFailedCount, measurement);
            }
        });
        meterListener.Start();

        var firstChannelClosedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int ackFaultInjected = 0;
        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>(eventType, version: 1);

        int handlerInvocations = 0;
        await using ServiceProvider services = ConsumerTestHelper.BuildEfConsumerServices(
            postgres.AdminConnectionString,
            schema,
            sc => sc.AddScoped<IIntegrationEventHandler<TestOrderGroupPlacedEvent>>(sp =>
                new CountingEfHandler(sp.GetRequiredService<ConsumerTestDbContext>(), TimeProvider.System, () => Interlocked.Increment(ref handlerInvocations))));

        var queueRegistration = ConsumerQueueRegistration.ForEfCore<ConsumerTestDbContext>(queueName, consumerModule, schema, producerModule, [eventType]);
        var consumerOptions = new RabbitMqConsumerOptions
        {
            RetryStages = ConsumerTestHelper.FastRetryStages,
            RecoveryInitialBackoff = TimeSpan.FromMilliseconds(50),
            RecoveryMaxBackoff = TimeSpan.FromMilliseconds(200)
        };

        await using var host = new RabbitMqConsumerHost(
            baseProvider,
            rabbitOptions,
            consumerOptions,
            [queueRegistration],
            registry,
            services.GetRequiredService<IServiceScopeFactory>(),
            new SystemTextJsonEnvelopeSerializer(),
            TimeProvider.System,
            NullLogger<RabbitMqConsumerHost>.Instance,
            beforeAckHookAsync: async (channel, token) =>
            {
                if (Interlocked.Exchange(ref ackFaultInjected, 1) == 0)
                {
                    await channel.CloseAsync(cancellationToken: token);
                    firstChannelClosedTcs.TrySetResult();
                }
            });

        await host.StartAsync(ct);
        await host.WaitUntilReadyAsync(ct);

        await using var publisher = ConsumerTestHelper.CreatePublisher(baseProvider, rabbitOptions);
        IntegrationEventEnvelope envelope = IntegrationEventEnvelope.Create(
            Guid.CreateVersion7(), eventType, 1, TimeProvider.System.GetUtcNow(), null, null, null,
            Guid.CreateVersion7().ToString("D"), 1, $$"""{"orderGroupId":"{{Guid.CreateVersion7()}}","totalAmount":77.00}""");

        await publisher.PublishEnvelopeAsync(envelope, producerModule, eventType, ct);

        await firstChannelClosedTcs.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);

        // After channel recovery, RabbitMQ redelivers the unacked message; inbox deduplication must ack & skip it.
        bool queueDrained = await ConsumerTestHelper.WaitUntilAsync(async () =>
        {
            await using IChannel ch = await baseProvider.CreateChannelAsync(ct);
            QueueDeclareOk ok = await ch.QueueDeclarePassiveAsync(queueName, ct);
            return ok.MessageCount == 0 && ok.ConsumerCount >= 1;
        }, TimeSpan.FromSeconds(10), ct);

        Assert.True(queueDrained);
        await host.StopAsync(ct);

        Assert.Equal(1, Volatile.Read(ref handlerInvocations));
        Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "inbox_messages", ct));
        Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "consumed_orders", ct));
        // Committed DB tx + ACK failure MUST be classified as consumed + ack.failed, NEVER as a failed business tx!
        Assert.Equal(1, Volatile.Read(ref processedConsumedCount));
        Assert.Equal(1, Volatile.Read(ref ackFailureCount));
        Assert.Equal(0, Volatile.Read(ref businessFailedCount));
    }

    [Fact]
    public async Task SameEventDeliveredToTwoIndependentModuleSchemas_BothProcessIndependently()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schemaA = $"dup_moda_{suffix}";
        string schemaB = $"dup_modb_{suffix}";
        string producerModule = $"ord_{suffix}";
        string moduleA = $"inv_{suffix}";
        string moduleB = $"rpt_{suffix}";
        string queueA = $"{moduleA}.on-{producerModule}";
        string queueB = $"{moduleB}.on-{producerModule}";
        string eventType = $"ordering.order-placed-{suffix}";

        await ConsumerTestHelper.CreateConsumerSchemaAsync(postgres.AdminConnectionString, schemaA, ct);
        await ConsumerTestHelper.CreateConsumerSchemaAsync(postgres.AdminConnectionString, schemaB, ct);

        var rabbitOptions = new RabbitMqOptions { ConnectionString = rabbitMq.ConnectionString, Mandatory = true };
        await using var connectionProvider = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        await ConsumerTestHelper.DeclareFastTopologyAsync(connectionProvider, producerModule, queueA, [eventType], ConsumerTestHelper.FastRetryStages, ct);
        await ConsumerTestHelper.DeclareFastTopologyAsync(connectionProvider, producerModule, queueB, [eventType], ConsumerTestHelper.FastRetryStages, ct);

        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>(eventType, version: 1);

        await using ServiceProvider services = ConsumerTestHelper.BuildDapperConsumerServices(
            postgres.AdminConnectionString,
            sc => sc.AddScoped<IIntegrationEventHandler<TestOrderGroupPlacedEvent>, DapperAuditHandler>());

        ConsumerQueueRegistration[] registrations =
        [
            ConsumerQueueRegistration.ForDapper(queueA, moduleA, schemaA, producerModule, [eventType]),
            ConsumerQueueRegistration.ForDapper(queueB, moduleB, schemaB, producerModule, [eventType])
        ];

        await using var host = new RabbitMqConsumerHost(
            connectionProvider, rabbitOptions, new RabbitMqConsumerOptions { RetryStages = ConsumerTestHelper.FastRetryStages },
            registrations, registry, services.GetRequiredService<IServiceScopeFactory>(),
            new SystemTextJsonEnvelopeSerializer(), TimeProvider.System, NullLogger<RabbitMqConsumerHost>.Instance);

        await host.StartAsync(ct);
        await host.WaitUntilReadyAsync(ct);

        await using var publisher = ConsumerTestHelper.CreatePublisher(connectionProvider, rabbitOptions);
        IntegrationEventEnvelope envelope = IntegrationEventEnvelope.Create(
            Guid.CreateVersion7(), eventType, 1, TimeProvider.System.GetUtcNow(), null, null, null,
            Guid.CreateVersion7().ToString("D"), 1, $$"""{"orderGroupId":"{{Guid.CreateVersion7()}}","totalAmount":120.00}""");

        await publisher.PublishEnvelopeAsync(envelope, producerModule, eventType, ct);

        bool bothCommitted = await ConsumerTestHelper.WaitUntilAsync(async () =>
            await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schemaA, "dapper_audit_entries", ct) == 1
            && await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schemaB, "dapper_audit_entries", ct) == 1,
            TimeSpan.FromSeconds(10),
            ct);

        Assert.True(bothCommitted);
        await host.StopAsync(ct);

        Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schemaA, "inbox_messages", ct));
        Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schemaB, "inbox_messages", ct));
    }

    private sealed class CountingEfHandler(ConsumerTestDbContext db, TimeProvider timeProvider, Action onHandle)
        : IIntegrationEventHandler<TestOrderGroupPlacedEvent>
    {
        public Task HandleAsync(ConsumeContext<TestOrderGroupPlacedEvent> context, CancellationToken cancellationToken)
        {
            onHandle();
            db.ConsumedOrders.Add(ConsumedOrderAggregate.Create(
                context.Message.OrderGroupId, context.Message.TotalAmount, $"evt:{context.EventId}", false, timeProvider));
            return Task.CompletedTask;
        }
    }

    private sealed class SlowCountingEfHandler(ConsumerTestDbContext db, TimeProvider timeProvider, Action onHandle)
        : IIntegrationEventHandler<TestOrderGroupPlacedEvent>
    {
        public async Task HandleAsync(ConsumeContext<TestOrderGroupPlacedEvent> context, CancellationToken cancellationToken)
        {
            await Task.Delay(120, cancellationToken);
            onHandle();
            db.ConsumedOrders.Add(ConsumedOrderAggregate.Create(
                context.Message.OrderGroupId, context.Message.TotalAmount, $"evt:{context.EventId}", false, timeProvider));
        }
    }

    private sealed class DapperAuditHandler(IConsumerTransactionAccessor txAccessor)
        : IIntegrationEventHandler<TestOrderGroupPlacedEvent>
    {
        public Task HandleAsync(ConsumeContext<TestOrderGroupPlacedEvent> context, CancellationToken cancellationToken) =>
            txAccessor.ExecuteAsync(
                $"""INSERT INTO "{txAccessor.Schema}".dapper_audit_entries (id, event_id, note) VALUES (@Id, @EventId, @Note);""",
                new { Id = Guid.CreateVersion7(), context.EventId, Note = $"schema:{txAccessor.Schema}" },
                cancellationToken: cancellationToken);
    }
}
