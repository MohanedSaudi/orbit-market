using Microsoft.EntityFrameworkCore;

using Npgsql;

using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;

namespace Orbit.BuildingBlocks.Infrastructure.Tests;

internal sealed record SampleAggregateId(Guid Value) : StronglyTypedId(Value);

internal sealed record SampleAggregateCreated(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid AggregateKey,
    string Name) : DomainEvent(EventId, OccurredAt);

internal sealed record SampleAggregateRenamed(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid AggregateKey,
    string NewName) : DomainEvent(EventId, OccurredAt)
{
    public override int Version => 2;
}

internal sealed record SampleAggregateInternalNoteRecorded(
    Guid EventId,
    DateTimeOffset OccurredAt,
    string Note) : DomainEvent(EventId, OccurredAt);

internal sealed record UnmappedSampleDomainEvent(
    Guid EventId,
    DateTimeOffset OccurredAt) : DomainEvent(EventId, OccurredAt);

internal sealed record SampleAggregateCreatedContract(Guid AggregateKey, string Name);

internal sealed record SampleAggregateRenamedContract(Guid AggregateKey, string NewName);

internal static class SampleOutboxMappers
{
    public const string ModuleACreatedEventType = "module-a.sample-aggregate-created";
    public const string ModuleARenamedEventType = "module-a.sample-aggregate-renamed";
    public const string ModuleBCreatedEventType = "module-b.sample-aggregate-created";
    public const string ModuleBRenamedEventType = "module-b.sample-aggregate-renamed";

    public static IOutboxEventMapper ModuleA { get; } = new OutboxEventMapper()
        .Map<SampleAggregateCreated>(
            ModuleACreatedEventType,
            e => new SampleAggregateCreatedContract(e.AggregateKey, e.Name))
        .Map<SampleAggregateRenamed>(
            ModuleARenamedEventType,
            e => new SampleAggregateRenamedContract(e.AggregateKey, e.NewName))
        .Ignore<SampleAggregateInternalNoteRecorded>();

    public static IOutboxEventMapper ModuleB { get; } = new OutboxEventMapper()
        .Map<SampleAggregateCreated>(
            ModuleBCreatedEventType,
            e => new SampleAggregateCreatedContract(e.AggregateKey, e.Name))
        .Map<SampleAggregateRenamed>(
            ModuleBRenamedEventType,
            e => new SampleAggregateRenamedContract(e.AggregateKey, e.NewName))
        .Ignore<SampleAggregateInternalNoteRecorded>();
}

internal sealed class SampleAggregate : AggregateRoot<SampleAggregateId>
{
    private SampleAggregate()
    {
        Name = string.Empty;
    }

    private SampleAggregate(SampleAggregateId id, string name, DateTimeOffset createdAt)
        : base(id)
    {
        Name = name;
        UpdatedAt = createdAt;
    }

    public string Name { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static SampleAggregate Create(string name, TimeProvider timeProvider)
    {
        var id = new SampleAggregateId(StronglyTypedId.NewGuid(timeProvider));
        var now = timeProvider.GetUtcNow();
        var aggregate = new SampleAggregate(id, name, now);
        aggregate.RaiseDomainEvent(new SampleAggregateCreated(
            StronglyTypedId.NewGuid(timeProvider),
            now,
            id.Value,
            name));
        return aggregate;
    }

    public void Rename(string newName, DateTimeOffset updatedAt, TimeProvider timeProvider)
    {
        Name = newName;
        UpdatedAt = updatedAt;
        RaiseDomainEvent(new SampleAggregateRenamed(
            StronglyTypedId.NewGuid(timeProvider),
            timeProvider.GetUtcNow(),
            Id.Value,
            newName));
    }

    public void RecordInternalNote(string note, TimeProvider timeProvider)
    {
        RaiseDomainEvent(new SampleAggregateInternalNoteRecorded(
            StronglyTypedId.NewGuid(timeProvider),
            timeProvider.GetUtcNow(),
            note));
    }
}

internal sealed class ModuleADbContext(
    DbContextOptions<ModuleADbContext> options,
    TimeProvider timeProvider,
    IOutboxContext? outboxContext = null,
    IOutboxEventMapper? outboxEventMapper = null)
    : ModuleDbContextBase(options, timeProvider, outboxContext, outboxEventMapper: outboxEventMapper ?? SampleOutboxMappers.ModuleA)
{
    public override string Schema => "module_a";

    public DbSet<SampleAggregate> Samples => Set<SampleAggregate>();

    protected override void ConfigureModuleModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SampleAggregate>(builder =>
        {
            builder.ToTable("samples");
            builder.HasKey(x => x.Id);
            builder.Property(x => x.Id)
                .HasColumnName("id")
                .HasConversion(id => id.Value, value => new SampleAggregateId(value));
            builder.Property(x => x.Name)
                .HasColumnName("name")
                .HasMaxLength(200)
                .IsRequired();
            builder.Property(x => x.UpdatedAt)
                .HasColumnName("updated_at")
                .IsRequired();
        });
    }
}

internal sealed class UnmappedModuleADbContext(
    DbContextOptions<UnmappedModuleADbContext> options,
    TimeProvider timeProvider) : ModuleDbContextBase(options, timeProvider)
{
    public override string Schema => "module_a";

    public DbSet<SampleAggregate> Samples => Set<SampleAggregate>();

    protected override void ConfigureModuleModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SampleAggregate>(builder =>
        {
            builder.ToTable("samples");
            builder.HasKey(x => x.Id);
            builder.Property(x => x.Id)
                .HasColumnName("id")
                .HasConversion(id => id.Value, value => new SampleAggregateId(value));
            builder.Property(x => x.Name)
                .HasColumnName("name")
                .HasMaxLength(200)
                .IsRequired();
            builder.Property(x => x.UpdatedAt)
                .HasColumnName("updated_at")
                .IsRequired();
        });
    }
}

internal sealed class ModuleBDbContext(
    DbContextOptions<ModuleBDbContext> options,
    TimeProvider timeProvider,
    IOutboxContext? outboxContext = null,
    IOutboxEventMapper? outboxEventMapper = null)
    : ModuleDbContextBase(options, timeProvider, outboxContext, outboxEventMapper: outboxEventMapper ?? SampleOutboxMappers.ModuleB)
{
    public override string Schema => "module_b";

    public DbSet<SampleAggregate> Samples => Set<SampleAggregate>();

    protected override void ConfigureModuleModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SampleAggregate>(builder =>
        {
            builder.ToTable("samples");
            builder.HasKey(x => x.Id);
            builder.Property(x => x.Id)
                .HasColumnName("id")
                .HasConversion(id => id.Value, value => new SampleAggregateId(value));
            builder.Property(x => x.Name)
                .HasColumnName("name")
                .HasMaxLength(200)
                .IsRequired();
            builder.Property(x => x.UpdatedAt)
                .HasColumnName("updated_at")
                .IsRequired();
        });
    }
}

internal sealed class TestTimeProvider(DateTimeOffset utcNow) : TimeProvider
{
    private DateTimeOffset _utcNow = utcNow.ToUniversalTime();

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
}

internal sealed class TestOutboxContext : IOutboxContext
{
    public string? CorrelationId { get; init; }

    public string? CausationId { get; init; }

    public string? TraceParent { get; init; }
}

internal static class TestSchemaBootstrapper
{
    public static async Task EnsureSchemaCreatedAsync(
        ModuleDbContextBase context,
        string adminConnectionString,
        CancellationToken cancellationToken)
    {
        var script = context.Database.GenerateCreateScript();
        await using var connection = new NpgsqlConnection(adminConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(script, connection);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
