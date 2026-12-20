using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ads.Domain.Campaigns;

internal sealed record TargetingRule
{
    public const int MaxKeywordLength = 64;

    private TargetingRule(
        IReadOnlyList<Guid> productIds,
        IReadOnlyList<Guid> categoryIds,
        IReadOnlyList<string> keywords)
    {
        ProductIds = productIds;
        CategoryIds = categoryIds;
        Keywords = keywords;
    }

    private TargetingRule()
    {
        ProductIds = [];
        CategoryIds = [];
        Keywords = [];
    }

    public IReadOnlyList<Guid> ProductIds { get; private init; }

    public IReadOnlyList<Guid> CategoryIds { get; private init; }

    public IReadOnlyList<string> Keywords { get; private init; }

    public static Result<TargetingRule> Create(
        IReadOnlyList<Guid> productIds,
        IReadOnlyList<Guid> categoryIds,
        IReadOnlyList<string> keywords)
    {
        ArgumentNullException.ThrowIfNull(productIds);
        ArgumentNullException.ThrowIfNull(categoryIds);
        ArgumentNullException.ThrowIfNull(keywords);

        if (productIds.Any(static id => id == Guid.Empty) || categoryIds.Any(static id => id == Guid.Empty))
        {
            return CampaignErrors.InvalidTargeting;
        }

        List<string> normalizedKeywords = [];
        HashSet<string> seenKeywords = new(StringComparer.Ordinal);
        foreach (string raw in keywords)
        {
            string trimmed = (raw ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(trimmed) || trimmed.Length > MaxKeywordLength)
            {
                return CampaignErrors.InvalidTargeting;
            }

            if (seenKeywords.Add(trimmed))
            {
                normalizedKeywords.Add(trimmed);
            }
        }

        Guid[] distinctProducts = [.. productIds.Distinct()];
        Guid[] distinctCategories = [.. categoryIds.Distinct()];

        if (distinctProducts.Length == 0 && distinctCategories.Length == 0 && normalizedKeywords.Count == 0)
        {
            return CampaignErrors.InvalidTargeting;
        }

        return Result.Success(new TargetingRule(distinctProducts, distinctCategories, normalizedKeywords));
    }
}
