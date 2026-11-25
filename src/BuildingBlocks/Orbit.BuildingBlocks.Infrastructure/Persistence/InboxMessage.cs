using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Orbit.BuildingBlocks.Infrastructure.Persistence;

/// <summary>Transactional inbox deduplication row stored in each module's own PostgreSQL schema.</summary>
public sealed class InboxMessage
{
    private InboxMessage()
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

    public static InboxMessage Create(
        Guid eventId,
        string type,
        int version,
        DateTimeOffset occurredAt,
        string? correlationId,
        string? causationId,
        string? traceParent,
        string aggregateId,
        long aggregateVersion,
        string payload,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        if (eventId == Guid.Empty)
        {
            throw new ArgumentException("Event id cannot be empty.", nameof(eventId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentOutOfRangeException.ThrowIfLessThan(version, 1);
        ArgumentException.ThrowIfNullOrWhiteSpace(aggregateId);
        ArgumentException.ThrowIfNullOrWhiteSpace(payload);

        return new InboxMessage
        {
            EventId = eventId,
            Type = type,
            Version = version,
            OccurredAt = occurredAt.ToUniversalTime(),
            CorrelationId = correlationId,
            CausationId = causationId,
            TraceParent = traceParent,
            AggregateId = aggregateId,
            AggregateVersion = aggregateVersion,
            Payload = payload,
            ProcessedAt = timeProvider.GetUtcNow()
        };
    }

    public void MarkProcessed(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        ProcessedAt = timeProvider.GetUtcNow();
        Error = null;
    }

    public void MarkFailed(string error)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        Error = error;
    }
}

internal sealed class InboxMessageConfiguration : IEntityTypeConfiguration<InboxMessage>
{
    public void Configure(EntityTypeBuilder<InboxMessage> builder)
    {
        builder.ToTable("inbox_messages");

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
    }
}
