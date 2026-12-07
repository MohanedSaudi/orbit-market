namespace Orbit.Modules.Pricing.Domain.Promotions;

internal interface IPromotionRepository
{
    Task<Promotion?> GetByIdAsync(PromotionId promotionId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Promotion>> GetActiveByStoreIdsAsync(
        IReadOnlyCollection<Guid> storeIds,
        DateTimeOffset asOfUtc,
        CancellationToken cancellationToken);

    void Add(Promotion promotion);

    Task<IReadOnlyList<Promotion>> GetExpiredActiveAsync(
        DateTimeOffset asOfUtc,
        int batchSize,
        CancellationToken cancellationToken);

    Task<PlatformCampaign?> GetPlatformCampaignByIdAsync(
        PlatformCampaignId campaignId,
        CancellationToken cancellationToken);

    void AddPlatformCampaign(PlatformCampaign campaign);

    Task<bool> HasStoreOptInForCampaignAsync(
        PlatformCampaignId campaignId,
        Guid storeId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<PromotionBudgetUsage>> GetActiveBudgetUsagesByOrderGroupAsync(
        Guid orderGroupId,
        Guid? storeId,
        CancellationToken cancellationToken);

    Task<bool> HasBudgetUsageForOrderGroupAsync(
        Guid orderGroupId,
        IReadOnlyCollection<PromotionId> promotionIds,
        CancellationToken cancellationToken);

    void AddBudgetUsage(PromotionBudgetUsage usage);
}
