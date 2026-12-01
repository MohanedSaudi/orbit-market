using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Domain.StoreCopies.Events;

namespace Orbit.Modules.Catalog.Domain.StoreCopies;

internal sealed class StoreSummary : AggregateRoot<StoreSummaryId>
{
    public const int MaxNameLength = 200;

    private StoreSummary()
    {
        Name = string.Empty;
    }

    private StoreSummary(
        StoreSummaryId id,
        string name,
        string? nameAr,
        bool isActive,
        long sourceAggregateVersion,
        DateTimeOffset refreshedAt)
        : base(id)
    {
        Name = name;
        NameAr = nameAr;
        IsActive = isActive;
        SourceAggregateVersion = sourceAggregateVersion;
        RefreshedAt = refreshedAt;
    }

    public string Name { get; private set; }

    public string? NameAr { get; private set; }

    public bool IsActive { get; private set; }

    public long SourceAggregateVersion { get; private set; }

    public DateTimeOffset RefreshedAt { get; private set; }

    public static Result<StoreSummary> Create(
        StoreSummaryId? id,
        string? name,
        string? nameAr,
        bool isActive,
        long sourceAggregateVersion,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (id is null)
        {
            return StoreSummaryErrors.StoreIdRequired;
        }

        if (sourceAggregateVersion < 0)
        {
            return StoreSummaryErrors.NegativeAggregateVersion;
        }

        Result<string> nameResult = NormalizeName(name);
        if (nameResult.IsFailure)
        {
            return Result.Failure<StoreSummary>(nameResult.Error);
        }

        Result<string?> nameArResult = NormalizeNameAr(nameAr);
        if (nameArResult.IsFailure)
        {
            return Result.Failure<StoreSummary>(nameArResult.Error);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        StoreSummary summary = new(
            id,
            nameResult.Value,
            nameArResult.Value,
            isActive,
            sourceAggregateVersion,
            now);

        summary.RaiseDomainEvent(new StoreSummaryRefreshedDomainEvent(
            StronglyTypedId.NewGuid(timeProvider),
            now,
            summary.Id,
            summary.Name,
            summary.NameAr,
            summary.IsActive));

        return Result.Success(summary);
    }

    public Result Refresh(
        string? name,
        string? nameAr,
        bool isActive,
        long sourceAggregateVersion,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (sourceAggregateVersion < 0)
        {
            return StoreSummaryErrors.NegativeAggregateVersion;
        }

        if (sourceAggregateVersion > 0 && sourceAggregateVersion < SourceAggregateVersion)
        {
            return Result.Success();
        }

        Result<string> nameResult = NormalizeName(name);
        if (nameResult.IsFailure)
        {
            return nameResult;
        }

        Result<string?> nameArResult = NormalizeNameAr(nameAr);
        if (nameArResult.IsFailure)
        {
            return nameArResult;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Name = nameResult.Value;
        NameAr = nameArResult.Value;
        IsActive = isActive;
        SourceAggregateVersion = sourceAggregateVersion;
        RefreshedAt = now;

        RaiseDomainEvent(new StoreSummaryRefreshedDomainEvent(
            StronglyTypedId.NewGuid(timeProvider),
            now,
            Id,
            Name,
            NameAr,
            IsActive));

        return Result.Success();
    }

    private static Result<string> NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return StoreSummaryErrors.NameRequired;
        }

        string trimmed = name.Trim();
        return trimmed.Length > MaxNameLength
            ? StoreSummaryErrors.NameRequired
            : Result.Success(trimmed);
    }

    private static Result<string?> NormalizeNameAr(string? nameAr)
    {
        if (string.IsNullOrWhiteSpace(nameAr))
        {
            return Result.Success<string?>(null);
        }

        string trimmed = nameAr.Trim();
        return trimmed.Length > MaxNameLength
            ? Result.Failure<string?>(StoreSummaryErrors.NameArTooLong)
            : Result.Success<string?>(trimmed);
    }
}
