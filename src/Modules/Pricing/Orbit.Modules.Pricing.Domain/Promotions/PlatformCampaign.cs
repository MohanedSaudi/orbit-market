using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.Discounts;

namespace Orbit.Modules.Pricing.Domain.Promotions;

internal sealed class PlatformCampaign : AggregateRoot<PlatformCampaignId>
{
    public const int MaxNameLength = 160;
    public const int MaxDescriptionLength = 512;

    private PlatformCampaign()
    {
        Name = string.Empty;
        EffectiveWindow = DateRange.Create(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddDays(1)).Value;
        Funding = DiscountFunding.Vendor;
    }

    private PlatformCampaign(
        PlatformCampaignId id,
        string name,
        string? description,
        DateRange effectiveWindow,
        DateTimeOffset now)
        : base(id)
    {
        Name = name;
        Description = description;
        EffectiveWindow = effectiveWindow;
        Funding = DiscountFunding.Vendor;
        IsActive = true;
        CreatedAt = now;
        UpdatedAt = now;
    }

    public string Name { get; private set; }

    public string? Description { get; private set; }

    public DateRange EffectiveWindow { get; private set; }

    public DiscountFunding Funding { get; private set; }

    public bool IsActive { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Result<PlatformCampaign> Create(
        string name,
        string? description,
        DateRange effectiveWindow,
        DiscountFunding funding,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(effectiveWindow);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (funding != DiscountFunding.Vendor)
        {
            return PromotionErrors.PlatformSubsidyNotPermitted;
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return PromotionErrors.InvalidCampaign;
        }

        string trimmedName = name.Trim();
        string? trimmedDescription = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (trimmedName.Length > MaxNameLength || (trimmedDescription?.Length > MaxDescriptionLength))
        {
            return PromotionErrors.InvalidCampaign;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        return Result.Success(new PlatformCampaign(
            PlatformCampaignId.New(timeProvider),
            trimmedName,
            trimmedDescription,
            effectiveWindow,
            now));
    }

    public Result ValidateOptIn(DateRange promotionWindow, DiscountFunding funding)
    {
        ArgumentNullException.ThrowIfNull(promotionWindow);

        if (funding != DiscountFunding.Vendor)
        {
            return PromotionErrors.PlatformSubsidyNotPermitted;
        }

        if (!IsActive)
        {
            return PromotionErrors.CampaignInactive;
        }

        if (promotionWindow.Start < EffectiveWindow.Start || promotionWindow.End > EffectiveWindow.End)
        {
            return PromotionErrors.CampaignWindowExceeded;
        }

        return Result.Success();
    }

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
