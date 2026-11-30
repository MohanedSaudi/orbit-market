using System.Diagnostics;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Domain;

namespace Orbit.BuildingBlocks.Infrastructure.Persistence;

/// <summary>
/// Base PostgreSQL <see cref="DbContext"/> enforcing one schema per module, <c>xmin</c> optimistic concurrency
/// on aggregates, UTC <c>timestamptz</c> conventions, and atomic transactional outbox persistence.
/// </summary>
public abstract class ModuleDbContextBase : DbContext
{
    private const string XminPropertyName = "xmin";

    private static readonly JsonSerializerOptions OutboxSerializerOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = null
    };

    private readonly TimeProvider _timeProvider;
    private readonly IOutboxContext? _outboxContext;
    private readonly ILogger? _logger;
    private readonly IOutboxEventMapper? _outboxEventMapper;

    protected ModuleDbContextBase(
        DbContextOptions options,
        TimeProvider timeProvider,
        IOutboxContext? outboxContext = null,
        ILogger? logger = null,
        IOutboxEventMapper? outboxEventMapper = null)
        : base(options)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        _timeProvider = timeProvider;
        _outboxContext = outboxContext;
        _logger = logger;
        _outboxEventMapper = outboxEventMapper;
    }

    public abstract string Schema { get; }

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public DbSet<InboxMessage> InboxMessages => Set<InboxMessage>();

    protected TimeProvider TimeProvider => _timeProvider;

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);
        base.ConfigureConventions(configurationBuilder);

        configurationBuilder
            .Properties<DateTimeOffset>()
            .HaveConversion<UtcDateTimeOffsetConverter>()
            .HaveColumnType("timestamp with time zone");

        configurationBuilder
            .Properties<DateTimeOffset?>()
            .HaveConversion<NullableUtcDateTimeOffsetConverter>()
            .HaveColumnType("timestamp with time zone");
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        ArgumentException.ThrowIfNullOrWhiteSpace(Schema);

        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfiguration(new OutboxMessageConfiguration());
        modelBuilder.ApplyConfiguration(new InboxMessageConfiguration());

        ConfigureModuleModel(modelBuilder);
        ConfigureAggregateXminConcurrency(modelBuilder);

        base.OnModelCreating(modelBuilder);
    }

    /// <summary>Override in module DbContexts to register module-specific entity configurations.</summary>
    protected virtual void ConfigureModuleModel(ModelBuilder modelBuilder)
    {
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        var (aggregates, stagedMessages) = StageOutboxMessages();
        try
        {
            var result = base.SaveChanges(acceptAllChangesOnSuccess);
            FinalizeOutboxCapture(aggregates, stagedMessages.Count);
            return result;
        }
        catch (DbUpdateConcurrencyException ex)
        {
            RevertStagedOutboxMessages(stagedMessages);
            RecordConcurrencyConflict(ex);
            throw;
        }
        catch
        {
            RevertStagedOutboxMessages(stagedMessages);
            throw;
        }
    }

    public override async Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        using var activity = PersistenceTelemetry.ActivitySource.StartActivity("persistence.save_changes");
        activity?.SetTag("orbit.db.schema", Schema);

        var (aggregates, stagedMessages) = StageOutboxMessages();
        activity?.SetTag("orbit.outbox.count", stagedMessages.Count);

        try
        {
            var result = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken).ConfigureAwait(false);
            FinalizeOutboxCapture(aggregates, stagedMessages.Count);
            return result;
        }
        catch (DbUpdateConcurrencyException ex)
        {
            RevertStagedOutboxMessages(stagedMessages);
            RecordConcurrencyConflict(ex);
            activity?.SetStatus(ActivityStatusCode.Error, "ConcurrencyConflict");
            throw;
        }
        catch (Exception ex)
        {
            RevertStagedOutboxMessages(stagedMessages);
            activity?.SetStatus(ActivityStatusCode.Error, ex.GetType().Name);
            throw;
        }
    }

    private static void ConfigureAggregateXminConcurrency(ModelBuilder modelBuilder)
    {
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (entityType.IsOwned() || !typeof(IHasDomainEvents).IsAssignableFrom(entityType.ClrType))
            {
                continue;
            }

            modelBuilder.Entity(entityType.ClrType)
                .Property<uint>(XminPropertyName)
                .IsRowVersion();
        }
    }

    /// <summary>
    /// Maps an aggregate domain event to a stable Contracts outbox descriptor.
    /// Returns <c>null</c> for internal-only domain events. Throws if no mapper is configured.
    /// </summary>
    protected virtual OutboxEventDescriptor? MapDomainEventToOutbox(IDomainEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);

        if (_outboxEventMapper is null)
        {
            throw new InvalidOperationException(
                $"Cannot stage domain event '{domainEvent.GetType().Name}' in schema '{Schema}' without a configured " +
                $"{nameof(IOutboxEventMapper)} or {nameof(MapDomainEventToOutbox)} override. " +
                "Outbox rows must use stable Contracts event names, never Domain CLR FullNames.");
        }

        return _outboxEventMapper.Map(domainEvent);
    }

    private (List<IHasDomainEvents> Aggregates, List<OutboxMessage> StagedMessages) StageOutboxMessages()
    {
        var aggregates = new List<IHasDomainEvents>();
        var stagedMessages = new List<OutboxMessage>();

        var traceParent = _outboxContext?.TraceParent ?? Activity.Current?.Id;
        var correlationId = _outboxContext?.CorrelationId;
        var causationId = _outboxContext?.CausationId;

        var entries = ChangeTracker
            .Entries<IHasDomainEvents>()
            .Where(static entry => entry.Entity.DomainEvents.Count > 0)
            .ToList();

        foreach (var entry in entries)
        {
            aggregates.Add(entry.Entity);

            var aggregateVersion = entry.Metadata.FindProperty(XminPropertyName) is not null
                && entry.Property(XminPropertyName).CurrentValue is uint xminValue
                ? (long)xminValue
                : 0L;

            foreach (var domainEvent in entry.Entity.DomainEvents)
            {
                OutboxEventDescriptor? descriptor = MapDomainEventToOutbox(domainEvent);
                if (descriptor is null)
                {
                    continue;
                }

                var payload = JsonSerializer.Serialize(
                    descriptor.Payload,
                    descriptor.Payload.GetType(),
                    OutboxSerializerOptions);

                var message = OutboxMessage.Create(
                    eventId: domainEvent.EventId,
                    type: descriptor.EventType,
                    version: descriptor.Version,
                    occurredAt: domainEvent.OccurredAt == default ? _timeProvider.GetUtcNow() : domainEvent.OccurredAt,
                    correlationId: correlationId,
                    causationId: causationId,
                    traceParent: traceParent,
                    aggregateId: entry.Entity.AggregateId,
                    aggregateVersion: aggregateVersion,
                    payload: payload);

                stagedMessages.Add(message);
            }
        }

        if (stagedMessages.Count > 0)
        {
            OutboxMessages.AddRange(stagedMessages);
        }

        return (aggregates, stagedMessages);
    }

    private void FinalizeOutboxCapture(List<IHasDomainEvents> aggregates, int stagedCount)
    {
        foreach (var aggregate in aggregates)
        {
            aggregate.ClearDomainEvents();
        }

        if (stagedCount <= 0)
        {
            return;
        }

        PersistenceTelemetry.OutboxEnqueued.Add(stagedCount, new KeyValuePair<string, object?>("orbit.db.schema", Schema));
        if (_logger is not null)
        {
            PersistenceLog.OutboxMessagesPersisted(_logger, stagedCount, Schema);
        }
    }

    private void RevertStagedOutboxMessages(List<OutboxMessage> stagedMessages)
    {
        foreach (var message in stagedMessages)
        {
            Entry(message).State = EntityState.Detached;
        }
    }

    private void RecordConcurrencyConflict(DbUpdateConcurrencyException exception)
    {
        PersistenceTelemetry.ConcurrencyConflicts.Add(1, new KeyValuePair<string, object?>("orbit.db.schema", Schema));
        if (_logger is not null)
        {
            PersistenceLog.ConcurrencyConflict(_logger, exception, Schema);
        }
    }

    private sealed class UtcDateTimeOffsetConverter : ValueConverter<DateTimeOffset, DateTimeOffset>
    {
        public UtcDateTimeOffsetConverter()
            : base(
                value => value.ToUniversalTime(),
                value => value.ToUniversalTime())
        {
        }
    }

    private sealed class NullableUtcDateTimeOffsetConverter : ValueConverter<DateTimeOffset?, DateTimeOffset?>
    {
        public NullableUtcDateTimeOffsetConverter()
            : base(
                value => value.HasValue ? value.Value.ToUniversalTime() : null,
                value => value.HasValue ? value.Value.ToUniversalTime() : null)
        {
        }
    }
}
