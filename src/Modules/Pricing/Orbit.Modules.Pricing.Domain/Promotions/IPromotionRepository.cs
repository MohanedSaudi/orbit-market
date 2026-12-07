namespace Orbit.Modules.Pricing.Domain.Promotions;

internal interface IPromotionRepository
{
    Task<Promotion?> GetByIdAsync(PromotionId promotionId, CancellationToken cancellationToken);

    void Add(Promotion promotion);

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
