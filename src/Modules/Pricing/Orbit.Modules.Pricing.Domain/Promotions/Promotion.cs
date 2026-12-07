using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.Engine;

namespace Orbit.Modules.Pricing.Domain.Promotions;

internal sealed class Promotion : AggregateRoot<PromotionId>
{
    public const int MaxNameLength = 160;

    private Promotion()
    {
        Name = string.Empty;
        EffectiveWindow = DateRange.Create(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddDays(1)).Value;
        Budget = PromotionBudget.Create(null, Currency.Egp).Value;
    }

    private Promotion(
        PromotionId id,
        Guid storeId,
        string name,
        PromotionStage stage,
        PromotionStackingGroup stackingGroup,
        int priority,
        DateRange effectiveWindow,
        PromotionBudget budget,
        bool allowsCouponStacking,
        DateTimeOffset now)
        : base(id)
    {
        StoreId = storeId;
        Name = name;
        Stage = stage;
        StackingGroup = stackingGroup;
        Priority = priority;
        EffectiveWindow = effectiveWindow;
        Budget = budget;
        AllowsCouponStacking = allowsCouponStacking;
        IsActive = true;
        CreatedAt = now;
        UpdatedAt = now;
    }

    public Guid StoreId { get; private set; }

    public string Name { get; private set; }

    public PromotionStage Stage { get; private set; }

    public PromotionStackingGroup StackingGroup { get; private set; }

    public int Priority { get; private set; }

    public DateRange EffectiveWindow { get; private set; }

    public PromotionBudget Budget { get; private set; }

    public bool AllowsCouponStacking { get; private set; }

    public bool IsActive { get; private set; }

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
        TimeProvider timeProvider)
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

        DateTimeOffset now = timeProvider.GetUtcNow();
        return Result.Success(new Promotion(
            PromotionId.New(timeProvider),
            storeId,
            trimmedName,
            stage,
            stackingGroup,
            priority,
            effectiveWindow,
            budget,
            allowsCouponStacking,
            now));
    }

    public bool IsEffectiveAt(DateTimeOffset at) => EffectiveWindow.Contains(at);

    public void Activate(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        IsActive = true;
        UpdatedAt = timeProvider.GetUtcNow();
    }

    public void Deactivate(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        IsActive = false;
        UpdatedAt = timeProvider.GetUtcNow();
    }
}
