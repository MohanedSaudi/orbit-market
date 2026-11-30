using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.BuildingBlocks.Infrastructure.Persistence;

/// <summary>Transactional outbox envelope stored in each module's own PostgreSQL schema.</summary>
public sealed class OutboxMessage
{
    private OutboxMessage()
    {
        Type = string.Empty;
        AggregateId = string.Empty;
        Payload = string.Empty;
    }

    public Guid EventId { get; private set; }

    public string Type { get; private set; }

    public int Version { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public string? CorrelationId { get; private set; }

    public string? CausationId { get; private set; }

    public string? TraceParent { get; private set; }

    public string AggregateId { get; private set; }

    public long AggregateVersion { get; private set; }

    public string Payload { get; private set; }

    public DateTimeOffset? ProcessedAt { get; private set; }

    public string? Error { get; private set; }

    public int AttemptCount { get; private set; }

    public DateTimeOffset? NextAttemptAt { get; private set; }

    public DateTimeOffset? QuarantinedAt { get; private set; }

    public static OutboxMessage Create(
        Guid eventId,
        string type,
        int version,
        DateTimeOffset occurredAt,
        string? correlationId,
        string? causationId,
        string? traceParent,
        string aggregateId,
        long aggregateVersion,
        string payload)
    {
        if (eventId == Guid.Empty)
        {
            throw new ArgumentException("Event id cannot be empty.", nameof(eventId));
        }

        string normalizedType = IntegrationEventTypeRegistry.ValidateEventTypeName(type);
        ArgumentOutOfRangeException.ThrowIfLessThan(version, 1);
        ArgumentException.ThrowIfNullOrWhiteSpace(aggregateId);
        ArgumentException.ThrowIfNullOrWhiteSpace(payload);

        return new OutboxMessage
        {
            EventId = eventId,
            Type = normalizedType,
            Version = version,
            OccurredAt = occurredAt.ToUniversalTime(),
            CorrelationId = correlationId,
            CausationId = causationId,
            TraceParent = traceParent,
            AggregateId = aggregateId,
            AggregateVersion = aggregateVersion,
            Payload = payload
        };
    }

    public void MarkProcessed(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        ProcessedAt = timeProvider.GetUtcNow();
        Error = null;
        NextAttemptAt = null;
    }

    public void ScheduleRetry(string error, DateTimeOffset nextAttemptAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        AttemptCount++;
        Error = error;
        NextAttemptAt = nextAttemptAt.ToUniversalTime();
    }

    public void Quarantine(string error, TimeProvider timeProvider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        ArgumentNullException.ThrowIfNull(timeProvider);
        AttemptCount++;
        Error = error;
        NextAttemptAt = null;
        QuarantinedAt = timeProvider.GetUtcNow();
    }

    public void MarkFailed(string error)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        Error = error;
    }
}

internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("outbox_messages");

        builder.HasKey(x => x.EventId);
        builder.Property(x => x.EventId).HasColumnName("event_id").ValueGeneratedNever();
        builder.Property(x => x.Type).HasColumnName("type").HasMaxLength(256).IsRequired();
        builder.Property(x => x.Version).HasColumnName("version").IsRequired();
        builder.Property(x => x.OccurredAt).HasColumnName("occurred_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.CorrelationId).HasColumnName("correlation_id").HasMaxLength(128);
        builder.Property(x => x.CausationId).HasColumnName("causation_id").HasMaxLength(128);
        builder.Property(x => x.TraceParent).HasColumnName("trace_parent").HasMaxLength(128);
        builder.Property(x => x.AggregateId).HasColumnName("aggregate_id").HasMaxLength(128).IsRequired();
        builder.Property(x => x.AggregateVersion).HasColumnName("aggregate_version").IsRequired();
        builder.Property(x => x.Payload).HasColumnName("payload").HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.ProcessedAt).HasColumnName("processed_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.Error).HasColumnName("error").HasColumnType("text");
        builder.Property(x => x.AttemptCount).HasColumnName("attempt_count").HasDefaultValue(0).IsRequired();
        builder.Property(x => x.NextAttemptAt).HasColumnName("next_attempt_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.QuarantinedAt).HasColumnName("quarantined_at").HasColumnType("timestamp with time zone");

        builder.HasIndex(x => new { x.OccurredAt, x.EventId })
            .HasDatabaseName("ix_outbox_messages_unprocessed")
            .HasFilter("processed_at IS NULL AND quarantined_at IS NULL");

        builder.HasIndex(x => new { x.QuarantinedAt, x.EventId })
            .HasDatabaseName("ix_outbox_messages_quarantined")
            .HasFilter("quarantined_at IS NOT NULL");
    }
}
