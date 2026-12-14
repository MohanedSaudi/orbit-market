using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Commission;

/// <summary>
/// Category-level base commission rate and optional minimum per-item fee owned by the Payments module.
/// </summary>
internal sealed class CategoryCommissionRate : AggregateRoot<CategoryCommissionRateId>
{
    public const int MaxCategoryNameLength = 128;

    private CategoryCommissionRate()
    {
        MinItemFee = Money.Zero(Currency.Egp);
    }

    private CategoryCommissionRate(
        CategoryCommissionRateId id,
        Guid categoryId,
        string? categoryName,
        decimal baseRate,
        Money minItemFee,
        Guid updatedBy,
        DateTimeOffset now)
        : base(id)
    {
        CategoryId = categoryId;
        CategoryName = categoryName;
        BaseRate = baseRate;
        MinItemFee = minItemFee;
        UpdatedBy = updatedBy;
        CreatedAt = now;
        UpdatedAt = now;
    }

    public Guid CategoryId { get; private set; }

    public string? CategoryName { get; private set; }

    public decimal BaseRate { get; private set; }

    public Money MinItemFee { get; private set; }

    public Guid UpdatedBy { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Result<CategoryCommissionRate> Create(
        Guid categoryId,
        string? categoryName,
        decimal baseRate,
        Money minItemFee,
        Guid updatedBy,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(minItemFee);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (categoryId == Guid.Empty)
        {
            return CommissionErrors.InvalidCategoryId;
        }

        if (updatedBy == Guid.Empty)
        {
            return CommissionErrors.InvalidActorId;
        }

        Result<string?> normalizedName = NormalizeCategoryName(categoryName);
        if (normalizedName.IsFailure)
        {
            return normalizedName.Error;
        }

        if (baseRate < 0m || baseRate > 1m)
        {
            return CommissionErrors.InvalidBaseRate;
        }

        if (minItemFee.MinorUnits < 0)
        {
            return CommissionErrors.InvalidMinItemFee;
        }

        return Result.Success(new CategoryCommissionRate(
            CategoryCommissionRateId.New(timeProvider),
            categoryId,
            normalizedName.Value,
            baseRate,
            minItemFee,
            updatedBy,
            timeProvider.GetUtcNow()));
    }

    public Result Update(
        decimal baseRate,
        Money minItemFee,
        string? categoryName,
        Guid updatedBy,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(minItemFee);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (updatedBy == Guid.Empty)
        {
            return CommissionErrors.InvalidActorId;
        }

        Result<string?> normalizedName = NormalizeCategoryName(categoryName);
        if (normalizedName.IsFailure)
        {
            return normalizedName.Error;
        }

        if (baseRate < 0m || baseRate > 1m)
        {
            return CommissionErrors.InvalidBaseRate;
        }

        if (minItemFee.MinorUnits < 0)
        {
            return CommissionErrors.InvalidMinItemFee;
        }

        BaseRate = baseRate;
        MinItemFee = minItemFee;
        if (normalizedName.Value is not null)
        {
            CategoryName = normalizedName.Value;
        }

        UpdatedBy = updatedBy;
        UpdatedAt = timeProvider.GetUtcNow();
        return Result.Success();
    }

    private static Result<string?> NormalizeCategoryName(string? categoryName)
    {
        if (string.IsNullOrWhiteSpace(categoryName))
        {
            return Result.Success<string?>(null);
        }

        string trimmed = categoryName.Trim();
        return trimmed.Length > MaxCategoryNameLength
            ? Result.Failure<string?>(CommissionErrors.InvalidCategoryName)
            : Result.Success<string?>(trimmed);
    }
}
