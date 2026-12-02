using System.Text.RegularExpressions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.BuildingBlocks.Application.Idempotency;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.BuildingBlocks.Infrastructure.Idempotency;

/// <summary>Canonical persisted status values for <see cref="IdempotencyRecord"/> rows.</summary>
public static class IdempotencyRecordStatuses
{
    public const string InProgress = "InProgress";

    public const string Completed = "Completed";
}

/// <summary>PostgreSQL persistence entity for HTTP <c>Idempotency-Key</c> deduplication within a module's schema.</summary>
public sealed class IdempotencyRecord
{
    private IdempotencyRecord()
    {
        Scope = string.Empty;
        IdempotencyKey = string.Empty;
        RequestHash = string.Empty;
        Status = IdempotencyRecordStatuses.InProgress;
    }

    public Guid Id { get; private set; }

    public string Scope { get; private set; }

    public string IdempotencyKey { get; private set; }

    public string RequestHash { get; private set; }

    public string Status { get; private set; }

    public bool? IsSuccess { get; private set; }

    public string? ResponsePayload { get; private set; }

    public string? ErrorCode { get; private set; }

    public string? ErrorDescription { get; private set; }

    public int? ErrorType { get; private set; }

    public string? ErrorValidationErrors { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public static IdempotencyRecord CreateInProgress(
        string scope,
        string idempotencyKey,
        string requestHash,
        TimeSpan timeToLive,
        TimeProvider timeProvider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(requestHash);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeToLive, TimeSpan.Zero);
        ArgumentNullException.ThrowIfNull(timeProvider);

        DateTimeOffset now = timeProvider.GetUtcNow();
        return new IdempotencyRecord
        {
            Id = StronglyTypedId.NewGuid(timeProvider),
            Scope = scope,
            IdempotencyKey = idempotencyKey,
            RequestHash = requestHash,
            Status = IdempotencyRecordStatuses.InProgress,
            CreatedAt = now,
            ExpiresAt = now.Add(timeToLive)
        };
    }

    public void MarkCompleted(
        SerializedIdempotencyResult result,
        TimeSpan timeToLive,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeToLive, TimeSpan.Zero);
        ArgumentNullException.ThrowIfNull(timeProvider);

        DateTimeOffset completedAt = timeProvider.GetUtcNow();
        Status = IdempotencyRecordStatuses.Completed;
        IsSuccess = result.IsSuccess;
        ResponsePayload = result.ResponsePayload;
        ErrorCode = result.ErrorCode;
        ErrorDescription = result.ErrorDescription;
        ErrorType = result.ErrorType;
        ErrorValidationErrors = result.ErrorValidationErrors;
        CompletedAt = completedAt;
        ExpiresAt = completedAt.Add(timeToLive);
    }
}

/// <summary>
/// EF Core entity configuration for <see cref="IdempotencyRecord"/>. Apply in a module's
/// <c>ConfigureModuleModel</c> to provision <c>idempotency_records</c> in that module's PostgreSQL schema.
/// </summary>
public sealed partial class IdempotencyRecordConfiguration(string? schema = null) : IEntityTypeConfiguration<IdempotencyRecord>
{
    public const string TableName = "idempotency_records";

    public const string ScopeKeyUniqueIndexName = "ux_idempotency_records_scope_key";

    public const string ExpiresAtIndexName = "ix_idempotency_records_expires_at";

    public const string StatusCheckConstraintName = "ck_idempotency_records_status";

    private readonly string? _schema = schema is null ? null : ValidateSchemaName(schema);

    public void Configure(EntityTypeBuilder<IdempotencyRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable(
            TableName,
            _schema,
            table => table.HasCheckConstraint(
                StatusCheckConstraintName,
                $"status IN ('{IdempotencyRecordStatuses.InProgress}', '{IdempotencyRecordStatuses.Completed}')"));

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.Scope).HasColumnName("scope").HasMaxLength(IdempotencyOptions.MaxScopeLength).IsRequired();
        builder.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(IdempotencyOptions.MaxKeyLength).IsRequired();
        builder.Property(x => x.RequestHash).HasColumnName("request_hash").HasMaxLength(64).IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(32).IsRequired();
        builder.Property(x => x.IsSuccess).HasColumnName("is_success");
        builder.Property(x => x.ResponsePayload).HasColumnName("response_payload").HasColumnType("jsonb");
        builder.Property(x => x.ErrorCode).HasColumnName("error_code").HasMaxLength(128);
        builder.Property(x => x.ErrorDescription).HasColumnName("error_description").HasColumnType("text");
        builder.Property(x => x.ErrorType).HasColumnName("error_type");
        builder.Property(x => x.ErrorValidationErrors).HasColumnName("error_validation_errors").HasColumnType("jsonb");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.CompletedAt).HasColumnName("completed_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.ExpiresAt).HasColumnName("expires_at").HasColumnType("timestamp with time zone").IsRequired();

        builder.HasIndex(x => new { x.Scope, x.IdempotencyKey })
            .HasDatabaseName(ScopeKeyUniqueIndexName)
            .IsUnique();

        builder.HasIndex(x => x.ExpiresAt)
            .HasDatabaseName(ExpiresAtIndexName);
    }

    internal static string ValidateSchemaName(string schema)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);
        if (!SchemaNameRegex().IsMatch(schema))
        {
            throw new ArgumentException(
                $"Invalid PostgreSQL schema identifier '{schema}'. Expected lowercase letters, digits, and underscores starting with a letter.",
                nameof(schema));
        }

        return schema;
    }

    [GeneratedRegex("^[a-z][a-z0-9_]{0,62}$", RegexOptions.CultureInvariant)]
    private static partial Regex SchemaNameRegex();
}
