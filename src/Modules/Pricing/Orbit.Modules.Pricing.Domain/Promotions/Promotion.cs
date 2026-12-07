using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.Discounts;
using Orbit.Modules.Pricing.Domain.Engine;
using Orbit.Modules.Pricing.Domain.Promotions.Events;

namespace Orbit.Modules.Pricing.Domain.Promotions;

internal sealed class Promotion : AggregateRoot<PromotionId>
{
    public const int MaxNameLength = 160;

    private Promotion()
    {
        Name = string.Empty;
        EffectiveWindow = DateRange.Create(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddDays(1)).Value;
        Budget = PromotionBudget.Create(null, Currency.Egp).Value;
        Rule = PromotionRule.Default(Currency.Egp);
    }

    private Promotion(
        PromotionId id,
        Guid storeId,
        PlatformCampaignId? campaignId,
        string name,
        PromotionStage stage,
        PromotionStackingGroup stackingGroup,
        int priority,
        DateRange effectiveWindow,
        PromotionBudget budget,
        PromotionRule rule,
        bool allowsCouponStacking,
        DateTimeOffset now)
        : base(id)
    {
        StoreId = storeId;
        CampaignId = campaignId;
        Name = name;
        Stage = stage;
        StackingGroup = stackingGroup;
        Priority = priority;
        EffectiveWindow = effectiveWindow;
        Budget = budget;
        Rule = rule;
        AllowsCouponStacking = allowsCouponStacking;
        IsActive = true;
        CreatedAt = now;
        UpdatedAt = now;
    }

    public Guid StoreId { get; private set; }

    public PlatformCampaignId? CampaignId { get; private set; }

    public string Name { get; private set; }

    public PromotionStage Stage { get; private set; }

    public PromotionStackingGroup StackingGroup { get; private set; }

    public int Priority { get; private set; }

    public DateRange EffectiveWindow { get; private set; }

    public PromotionBudget Budget { get; private set; }

    public PromotionRule Rule { get; private set; }

    public bool AllowsCouponStacking { get; private set; }

    public bool IsActive { get; private set; }

    public DateTimeOffset? ExpiredAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Result<Promotion> Create(
        Guid storeId,
        string name,
        PromotionStage stage,
        PromotionStackingGroup stackingGroup,
        int priority,
        DateRange effectiveWindow,
        PromotionBudget budget,
        bool allowsCouponStacking,
        TimeProvider timeProvider,
        PromotionRule? rule = null,
        PlatformCampaignId? campaignId = null)
    {
        ArgumentNullException.ThrowIfNull(effectiveWindow);
        ArgumentNullException.ThrowIfNull(budget);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (storeId == Guid.Empty || string.IsNullOrWhiteSpace(name))
        {
            return PromotionErrors.InvalidPromotion;
        }

        string trimmedName = name.Trim();
        if (trimmedName.Length > MaxNameLength)
        {
            return PromotionErrors.InvalidPromotion;
        }

        PromotionRule effectiveRule = rule ?? PromotionRule.Default(budget.Currency);
        if (effectiveRule.Funding != DiscountFunding.Vendor)
        {
            return PromotionErrors.PlatformSubsidyNotPermitted;
        }

        if (effectiveRule.Currency != budget.Currency)
        {
            return PromotionErrors.BudgetCurrencyMismatch;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Promotion promotion = new(
            PromotionId.New(timeProvider),
            storeId,
            campaignId,
            trimmedName,
            stage,
            stackingGroup,
            priority,
            effectiveWindow,
            budget,
            effectiveRule,
            allowsCouponStacking,
            now);

        promotion.RaiseDomainEvent(new PromotionActivatedDomainEvent(
            promotion.Id,
            storeId,
            campaignId?.Value,
            timeProvider));

        return Result.Success(promotion);
    }

    public bool IsEffectiveAt(DateTimeOffset at) => EffectiveWindow.Contains(at);

    public Result Update(
        string name,
        PromotionStage stage,
        PromotionStackingGroup stackingGroup,
        int priority,
        DateRange effectiveWindow,
        PromotionBudget budget,
        PromotionRule rule,
        bool allowsCouponStacking,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(effectiveWindow);
        ArgumentNullException.ThrowIfNull(budget);
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (ExpiredAt.HasValue)
        {
            return PromotionErrors.AlreadyExpired;
        }

        if (rule.Funding != DiscountFunding.Vendor)
        {
            return PromotionErrors.PlatformSubsidyNotPermitted;
        }

        if (rule.Currency != budget.Currency)
        {
            return PromotionErrors.BudgetCurrencyMismatch;
        }

        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > MaxNameLength)
        {
            return PromotionErrors.InvalidPromotion;
        }

        if (budget.TotalBudgetMinorUnits.HasValue && budget.TotalBudgetMinorUnits.Value < Budget.SpentBudgetMinorUnits)
        {
            return PromotionErrors.InvalidBudget;
        }

        Name = name.Trim();
        Stage = stage;
        StackingGroup = stackingGroup;
        Priority = priority;
        EffectiveWindow = effectiveWindow;
        Budget = budget;
        Rule = rule;
        AllowsCouponStacking = allowsCouponStacking;
        UpdatedAt = timeProvider.GetUtcNow();
        return Result.Success();
    }

    public void Activate(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        bool wasActive = IsActive;
        IsActive = true;
        ExpiredAt = null;
        UpdatedAt = timeProvider.GetUtcNow();

        if (!wasActive)
        {
            RaiseDomainEvent(new PromotionActivatedDomainEvent(Id, StoreId, CampaignId?.Value, timeProvider));
        }
    }

    public void Deactivate(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        IsActive = false;
        UpdatedAt = timeProvider.GetUtcNow();
    }

    public Result Expire(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (!IsActive || ExpiredAt.HasValue)
        {
            return PromotionErrors.AlreadyExpired;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        if (EffectiveWindow.End > now)
        {
            return PromotionErrors.NotExpiredYet;
        }

        IsActive = false;
        ExpiredAt = now;
        UpdatedAt = now;
        RaiseDomainEvent(new PromotionExpiredDomainEvent(
            Id,
            StoreId,
            CampaignId?.Value,
            Name,
            EffectiveWindow.End,
            Rule.TargetSkuIds,
            timeProvider));

        return Result.Success();
    }
}
