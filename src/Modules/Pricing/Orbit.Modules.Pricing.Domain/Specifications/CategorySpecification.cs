using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Pricing.Domain.Specifications;

internal sealed class CategorySpecification : IPricingSpecification
{
    private readonly HashSet<Guid> _allowedCategories;

    private CategorySpecification(HashSet<Guid> allowedCategories, Guid? storeId)
    {
        _allowedCategories = allowedCategories;
        StoreId = storeId;
    }

    public Guid? StoreId { get; }

    public IReadOnlySet<Guid> AllowedCategoryIds => _allowedCategories;

    public static Result<CategorySpecification> Create(IEnumerable<Guid> allowedCategoryIds, Guid? storeId = null)
    {
        ArgumentNullException.ThrowIfNull(allowedCategoryIds);

        if (storeId.HasValue && storeId.Value == Guid.Empty)
        {
            return SpecificationErrors.InvalidStoreId;
        }

        HashSet<Guid> set = [];
        foreach (Guid id in allowedCategoryIds)
        {
            if (id == Guid.Empty)
            {
                return SpecificationErrors.InvalidCategories;
            }

            set.Add(id);
        }

        if (set.Count == 0)
        {
            return SpecificationErrors.InvalidCategories;
        }

        return Result.Success(new CategorySpecification(set, storeId));
    }

    public bool Matches(PricingLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return (!StoreId.HasValue || line.StoreId == StoreId.Value)
            && _allowedCategories.Contains(line.CategoryId);
    }

    public Result Evaluate(PricingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        foreach (PricingLine line in context.Lines)
        {
            if (Matches(line))
            {
                return Result.Success();
            }
        }

        return SpecificationErrors.CategoryNotEligible;
    }
}
