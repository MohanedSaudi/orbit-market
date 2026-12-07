using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Pricing.Domain.Promotions;

internal enum PromotionBudgetUsageStatus
{
    Reserved = 0,
    Reverted = 1,
}

internal sealed class PromotionBudgetUsage : AggregateRoot<PromotionBudgetUsageId>
{
    private PromotionBudgetUsage()
    {
        PromotionId = PromotionId.From(Guid.Empty);
        Amount = Money.Zero(Currency.Egp);
    }

    private PromotionBudgetUsage(
        PromotionBudgetUsageId id,
        PromotionId promotionId,
        Guid storeId,
        Guid orderGroupId,
        Guid buyerId,
        Money amount,
        DateTimeOffset reservedAt)
        : base(id)
    {
        PromotionId = promotionId;
        StoreId = storeId;
        OrderGroupId = orderGroupId;
        BuyerId = buyerId;
        Amount = amount;
        Status = PromotionBudgetUsageStatus.Reserved;
        ReservedAt = reservedAt;
    }

    public PromotionId PromotionId { get; private set; }

    public Guid StoreId { get; private set; }

    public Guid OrderGroupId { get; private set; }

    public Guid BuyerId { get; private set; }

    public Money Amount { get; private set; }

    public PromotionBudgetUsageStatus Status { get; private set; }

    public DateTimeOffset ReservedAt { get; private set; }

    public DateTimeOffset? RevertedAt { get; private set; }

    public string? RevertReason { get; private set; }

    public static Result<PromotionBudgetUsage> Create(
        PromotionId promotionId,
        Guid storeId,
        Guid orderGroupId,
        Guid buyerId,
        Money amount,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(promotionId);
        ArgumentNullException.ThrowIfNull(amount);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (promotionId.Value == Guid.Empty
            || storeId == Guid.Empty
            || orderGroupId == Guid.Empty
            || buyerId == Guid.Empty
            || amount.IsZero)
        {
            return PromotionErrors.InvalidPromotion;
        }

        return Result.Success(new PromotionBudgetUsage(
            PromotionBudgetUsageId.New(timeProvider),
            promotionId,
            storeId,
            orderGroupId,
            buyerId,
            amount,
            timeProvider.GetUtcNow()));
    }

    public Result Revert(string reason, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status == PromotionBudgetUsageStatus.Reverted)
        {
            return PromotionErrors.AlreadyReverted;
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return PromotionErrors.InvalidRevertReason;
        }

        string trimmedReason = reason.Trim();
        if (trimmedReason.Length > 256)
        {
            trimmedReason = trimmedReason[..256];
        }

        Status = PromotionBudgetUsageStatus.Reverted;
        RevertedAt = timeProvider.GetUtcNow();
        RevertReason = trimmedReason;
        return Result.Success();
    }
}
