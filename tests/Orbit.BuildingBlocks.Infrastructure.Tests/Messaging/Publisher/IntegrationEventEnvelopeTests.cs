using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;
using Orbit.Worker.Outbox;

namespace Orbit.BuildingBlocks.Infrastructure.Tests.Messaging.Publisher;

public sealed class IntegrationEventEnvelopeTests
{
    private const string ValidTraceParent = "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01";

    [Fact]
    public void Envelope_SerializationRoundTrip_PreservesAllRequiredFields()
    {
        var eventId = Guid.CreateVersion7();
        var occurredAt = new DateTimeOffset(2026, 11, 25, 14, 30, 0, TimeSpan.FromHours(2));
        var envelope = IntegrationEventEnvelope.Create(
            eventId: eventId,
            type: "ordering.order-group-placed",
            version: 2,
            occurredAt: occurredAt,
            correlationId: "corr-123",
            causationId: "cause-456",
            traceParent: ValidTraceParent,
            aggregateId: "ord-789",
            aggregateVersion: 42,
            payload: """{"orderGroupId":"ord-789","totalMinor":15000}""");

        var serializer = new SystemTextJsonEnvelopeSerializer();
        ReadOnlyMemory<byte> bytes = serializer.SerializeEnvelope(envelope);
        IntegrationEventEnvelope roundTripped = serializer.DeserializeEnvelope(bytes);

        Assert.Equal(eventId, roundTripped.EventId);
        Assert.Equal("ordering.order-group-placed", roundTripped.Type);
        Assert.Equal(2, roundTripped.Version);
        Assert.Equal(occurredAt.ToUniversalTime(), roundTripped.OccurredAt);
        Assert.Equal(TimeSpan.Zero, roundTripped.OccurredAt.Offset);
        Assert.Equal("corr-123", roundTripped.CorrelationId);
        Assert.Equal("cause-456", roundTripped.CausationId);
        Assert.Equal(ValidTraceParent, roundTripped.TraceParent);
        Assert.Equal("ord-789", roundTripped.AggregateId);
        Assert.Equal(42, roundTripped.AggregateVersion);
        Assert.Equal("""{"orderGroupId":"ord-789","totalMinor":15000}""", roundTripped.Payload);
    }

    [Fact]
    public void Envelope_Create_RejectsInvalidRequiredFields()
    {
        var now = new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);

        Assert.Throws<ArgumentException>(() => IntegrationEventEnvelope.Create(
            Guid.Empty, "ordering.order-placed", 1, now, null, null, null, "agg-1", 0, "{}"));
        Assert.Throws<ArgumentException>(() => IntegrationEventEnvelope.Create(
            Guid.CreateVersion7(), "   ", 1, now, null, null, null, "agg-1", 0, "{}"));
        Assert.Throws<ArgumentOutOfRangeException>(() => IntegrationEventEnvelope.Create(
            Guid.CreateVersion7(), "ordering.order-placed", 0, now, null, null, null, "agg-1", 0, "{}"));
        Assert.Throws<ArgumentException>(() => IntegrationEventEnvelope.Create(
            Guid.CreateVersion7(), "ordering.order-placed", 1, now, null, null, null, "", 0, "{}"));
        Assert.Throws<ArgumentOutOfRangeException>(() => IntegrationEventEnvelope.Create(
            Guid.CreateVersion7(), "ordering.order-placed", 1, now, null, null, null, "agg-1", -1, "{}"));
        Assert.Throws<ArgumentException>(() => IntegrationEventEnvelope.Create(
            Guid.CreateVersion7(), "ordering.order-placed", 1, now, null, null, null, "agg-1", 0, " "));
    }

    [Fact]
    public void DefaultRoutingKeyResolver_BuildsModuleExchange_AndValidatesIdentifiers()
    {
        var resolver = new DefaultRoutingKeyResolver();
        var envelope = IntegrationEventEnvelope.Create(
            Guid.CreateVersion7(),
            "ordering.order-group-placed",
            1,
            new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero),
            null,
            null,
            null,
            "agg-1",
            1,
            "{}");

        Assert.Equal("orbit.ordering", resolver.ResolveExchange("ordering"));
        Assert.Equal("ordering.order-group-placed", resolver.ResolveRoutingKey("ordering", envelope));
        Assert.Equal("custom.route.key", resolver.ResolveRoutingKey("ordering", envelope, "custom.route.key"));

        Assert.Throws<ArgumentException>(() => resolver.ResolveExchange("Ordering;DROP TABLE"));
        Assert.Throws<ArgumentException>(() => resolver.ResolveExchange(""));
        Assert.Throws<ArgumentException>(() => resolver.ResolveExchange("123invalid"));
    }

    [Fact]
    public void TraceContextResolver_PreservesValidTraceParent_WhenNoActivityListenerRegistered()
    {
        Activity? previous = Activity.Current;
        Activity.Current = null;
        try
        {
            string? resolved = TraceContextResolver.ResolveOutgoingTraceParent(
                startedActivity: null,
                envelopeTraceParent: ValidTraceParent);

            Assert.Equal(ValidTraceParent, resolved);

            string? invalidResolved = TraceContextResolver.ResolveOutgoingTraceParent(
                startedActivity: null,
                envelopeTraceParent: "not-a-valid-traceparent");

            Assert.Null(invalidResolved);
        }
        finally
        {
            Activity.Current = previous;
        }
    }

    [Fact]
    public void OutboxSchemaBackoffState_AppliesBoundedExponentialBackoff_WithJitter_AndResetsOnRecovery()
    {
        var start = new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);
        var options = new OutboxPublisherOptions
        {
            InitialBackoff = TimeSpan.FromSeconds(1),
            MaxBackoff = TimeSpan.FromSeconds(30),
            BackoffJitterFactor = 0.0
        };

        var state = new OutboxSchemaBackoffState(options, static () => 0.5);

        Assert.False(state.IsInBackoff(start));

        TimeSpan[] expectedDelays =
        [
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(2),
            TimeSpan.FromSeconds(4),
            TimeSpan.FromSeconds(8),
            TimeSpan.FromSeconds(16),
            TimeSpan.FromSeconds(30),
            TimeSpan.FromSeconds(30)
        ];

        DateTimeOffset now = start;
        foreach (TimeSpan expected in expectedDelays)
        {
            TimeSpan delay = state.RecordFailure(now);
            Assert.Equal(expected, delay);
            Assert.True(state.IsInBackoff(now + TimeSpan.FromMilliseconds(1)));
            Assert.False(state.IsInBackoff(now + delay));
            now += delay;
        }

        state.Reset();
        Assert.False(state.IsInBackoff(now));
        Assert.Equal(TimeSpan.FromSeconds(1), state.RecordFailure(now));
    }

    [Fact]
    public void MessagingTelemetry_ExposesOrbitMessagingNames_AndEmitsToListeners()
    {
        Assert.Equal("Orbit.Messaging", MessagingTelemetry.ActivitySourceName);
        Assert.Equal("Orbit.Messaging", MessagingTelemetry.MeterName);

        List<string> recordedActivities = [];
        using var activityListener = new ActivityListener
        {
            ShouldListenTo = source => string.Equals(source.Name, MessagingTelemetry.ActivitySourceName, StringComparison.Ordinal),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStarted = activity => recordedActivities.Add(activity.OperationName)
        };
        ActivitySource.AddActivityListener(activityListener);

        long publishedCount = 0;
        using var meterListener = new MeterListener();
        meterListener.InstrumentPublished = (instrument, listener) =>
        {
            if (string.Equals(instrument.Meter.Name, MessagingTelemetry.MeterName, StringComparison.Ordinal))
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        meterListener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
        {
            if (string.Equals(instrument.Name, MessagingTelemetry.MessagesPublishedCounterName, StringComparison.Ordinal))
            {
                Interlocked.Add(ref publishedCount, measurement);
            }
        });
        meterListener.Start();

        using (Activity? activity = MessagingTelemetry.ActivitySource.StartActivity("messaging.test"))
        {
            Assert.NotNull(activity);
        }

        MessagingTelemetry.MessagesPublished.Add(1, new KeyValuePair<string, object?>("orbit.messaging.module", "ordering"));

        Assert.Contains("messaging.test", recordedActivities);
        Assert.True(Interlocked.Read(ref publishedCount) >= 1);
    }

    [Fact]
    public void OutboxRowRetryPolicy_AppliesExponentialDeferral_AndQuarantinesAtMaxAttempts()
    {
        var start = new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);
        var options = new OutboxPublisherOptions
        {
            MaxRowAttempts = 4,
            RowRetryInitialDelay = TimeSpan.FromSeconds(5),
            RowRetryMaxDelay = TimeSpan.FromSeconds(15),
            BackoffJitterFactor = 0.0
        };

        var policy = new OutboxRowRetryPolicy(options, static () => 0.5);

        OutboxRowFailureDecision attempt1 = policy.EvaluateFailure(currentAttemptCount: 0, start);
        Assert.Equal(1, attempt1.NextAttemptCount);
        Assert.False(attempt1.ShouldQuarantine);
        Assert.Equal(TimeSpan.FromSeconds(5), attempt1.RetryDelay);
        Assert.Equal(start.AddSeconds(5), attempt1.NextAttemptAt);
        Assert.Null(attempt1.QuarantinedAt);

        OutboxRowFailureDecision attempt2 = policy.EvaluateFailure(currentAttemptCount: 1, start.AddSeconds(5));
        Assert.Equal(2, attempt2.NextAttemptCount);
        Assert.False(attempt2.ShouldQuarantine);
        Assert.Equal(TimeSpan.FromSeconds(10), attempt2.RetryDelay);
        Assert.Equal(start.AddSeconds(15), attempt2.NextAttemptAt);
        Assert.Null(attempt2.QuarantinedAt);

        OutboxRowFailureDecision attempt3 = policy.EvaluateFailure(currentAttemptCount: 2, start.AddSeconds(15));
        Assert.Equal(3, attempt3.NextAttemptCount);
        Assert.False(attempt3.ShouldQuarantine);
        Assert.Equal(TimeSpan.FromSeconds(15), attempt3.RetryDelay);
        Assert.Equal(start.AddSeconds(30), attempt3.NextAttemptAt);
        Assert.Null(attempt3.QuarantinedAt);

        OutboxRowFailureDecision attempt4 = policy.EvaluateFailure(currentAttemptCount: 3, start.AddSeconds(30));
        Assert.Equal(4, attempt4.NextAttemptCount);
        Assert.True(attempt4.ShouldQuarantine);
        Assert.Null(attempt4.RetryDelay);
        Assert.Null(attempt4.NextAttemptAt);
        Assert.Equal(start.AddSeconds(30), attempt4.QuarantinedAt);
    }

    [Fact]
    public void OutboxPublisherOptions_Validate_RejectsInvalidRowRetrySettings()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new OutboxPublisherOptions { MaxRowAttempts = 0 }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new OutboxPublisherOptions { MaxRowAttempts = 101 }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new OutboxPublisherOptions { RowRetryInitialDelay = TimeSpan.Zero }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new OutboxPublisherOptions
        {
            RowRetryInitialDelay = TimeSpan.FromSeconds(30),
            RowRetryMaxDelay = TimeSpan.FromSeconds(10)
        }.Validate());
    }

    [Fact]
    public void SystemTextJsonEnvelopeSerializer_RejectsMalformedJson()
    {
        var serializer = new SystemTextJsonEnvelopeSerializer();
        ReadOnlyMemory<byte> invalidBytes = Encoding.UTF8.GetBytes("{not-json");

        Assert.Throws<MessageSerializationException>(() => serializer.DeserializeEnvelope(invalidBytes));
    }
}
