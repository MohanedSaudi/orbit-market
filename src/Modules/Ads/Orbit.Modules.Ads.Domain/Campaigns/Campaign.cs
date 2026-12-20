using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Domain.Campaigns.Events;

namespace Orbit.Modules.Ads.Domain.Campaigns;

internal sealed class Campaign : AggregateRoot<CampaignId>
{
    public const int MaxNameLength = 120;
    public const int MaxPauseReasonLength = 256;

    private Campaign(
        CampaignId id,
        Guid storeId,
        string name,
        Bid bid,
        DailyBudget dailyBudget,
        TargetingRule targeting,
        DateRange? schedule,
        DateTimeOffset now)
        : base(id)
    {
        StoreId = storeId;
        Name = name;
        Status = CampaignStatus.Draft;
        Bid = bid;
        DailyBudget = dailyBudget;
        Targeting = targeting;
        Schedule = schedule;
        CreatedAt = now;
        UpdatedAt = now;
    }

    private Campaign()
    {
        Name = string.Empty;
        Bid = null!;
        DailyBudget = null!;
        Targeting = null!;
    }

    public Guid StoreId { get; private init; }

    public string Name { get; private set; }

    public CampaignStatus Status { get; private set; }

    public Bid Bid { get; private set; }

    public DailyBudget DailyBudget { get; private set; }

    public TargetingRule Targeting { get; private set; }

    public DateRange? Schedule { get; private set; }

    public string? PauseReason { get; private set; }

    public DateTimeOffset CreatedAt { get; private init; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Result<Campaign> Create(
        Guid storeId,
        string name,
        Bid bid,
        DailyBudget dailyBudget,
        TargetingRule targeting,
        DateRange? schedule,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(bid);
        ArgumentNullException.ThrowIfNull(dailyBudget);
        ArgumentNullException.ThrowIfNull(targeting);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (storeId == Guid.Empty)
        {
            return CampaignErrors.InvalidStoreId;
        }

        string trimmedName = (name ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmedName) || trimmedName.Length > MaxNameLength)
        {
            return CampaignErrors.InvalidName;
        }

        if (bid.Currency != dailyBudget.Currency)
        {
            return CampaignErrors.CurrencyMismatch;
        }

        if (bid.MaxCpcMinorUnits > dailyBudget.LimitMinorUnits)
        {
            return CampaignErrors.BidExceedsDailyBudget;
        }

        Campaign campaign = new(
            CampaignId.New(timeProvider),
            storeId,
            trimmedName,
            bid,
            dailyBudget,
            targeting,
            schedule,
            timeProvider.GetUtcNow());

        campaign.RaiseDomainEvent(new CampaignCreatedDomainEvent(
            campaign.Id,
            campaign.StoreId,
            campaign.Name,
            timeProvider));

        return Result.Success(campaign);
    }

    public Result Activate(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status is CampaignStatus.Active or CampaignStatus.Ended)
        {
            return CampaignErrors.InvalidStatusTransition;
        }

        if (DailyBudget.IsExhausted)
        {
            return CampaignErrors.DailyBudgetExhausted;
        }

        Status = CampaignStatus.Active;
        PauseReason = null;
        UpdatedAt = timeProvider.GetUtcNow();

        RaiseDomainEvent(new CampaignActivatedDomainEvent(Id, StoreId, timeProvider));
        return Result.Success();
    }

    public Result Pause(string reason, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status is CampaignStatus.Paused or CampaignStatus.Ended)
        {
            return CampaignErrors.InvalidStatusTransition;
        }

        string trimmedReason = (reason ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmedReason) || trimmedReason.Length > MaxPauseReasonLength)
        {
            return CampaignErrors.InvalidPauseReason;
        }

        Status = CampaignStatus.Paused;
        PauseReason = trimmedReason;
        UpdatedAt = timeProvider.GetUtcNow();

        RaiseDomainEvent(new CampaignPausedDomainEvent(Id, StoreId, trimmedReason, timeProvider));
        return Result.Success();
    }

    public Result Resume(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status != CampaignStatus.Paused)
        {
            return CampaignErrors.InvalidStatusTransition;
        }

        if (DailyBudget.IsExhausted)
        {
            return CampaignErrors.DailyBudgetExhausted;
        }

        Status = CampaignStatus.Active;
        PauseReason = null;
        UpdatedAt = timeProvider.GetUtcNow();

        RaiseDomainEvent(new CampaignActivatedDomainEvent(Id, StoreId, timeProvider));
        return Result.Success();
    }

    public Result UpdateBid(Bid newBid, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(newBid);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status == CampaignStatus.Ended)
        {
            return CampaignErrors.InvalidStatusTransition;
        }

        if (newBid.Currency != DailyBudget.Currency)
        {
            return CampaignErrors.CurrencyMismatch;
        }

        if (newBid.MaxCpcMinorUnits > DailyBudget.LimitMinorUnits)
        {
            return CampaignErrors.BidExceedsDailyBudget;
        }

        Bid = newBid;
        UpdatedAt = timeProvider.GetUtcNow();
        return Result.Success();
    }

    public Result UpdateDailyBudget(Money newLimit, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(newLimit);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status == CampaignStatus.Ended)
        {
            return CampaignErrors.InvalidStatusTransition;
        }

        Result<DailyBudget> updated = DailyBudget.UpdateLimit(newLimit);
        if (updated.IsFailure)
        {
            return updated.Error;
        }

        if (Bid.MaxCpcMinorUnits > updated.Value.LimitMinorUnits)
        {
            return CampaignErrors.BidExceedsDailyBudget;
        }

        DailyBudget = updated.Value;
        UpdatedAt = timeProvider.GetUtcNow();
        return Result.Success();
    }

    public Result RecordClickSpend(Money chargedAmount, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(chargedAmount);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status != CampaignStatus.Active)
        {
            return CampaignErrors.InvalidStatusTransition;
        }

        Result<DailyBudget> spent = DailyBudget.TrySpend(chargedAmount);
        if (spent.IsFailure)
        {
            return spent.Error;
        }

        DailyBudget = spent.Value;
        UpdatedAt = timeProvider.GetUtcNow();

        if (DailyBudget.IsExhausted)
        {
            Status = CampaignStatus.BudgetExhausted;
            RaiseDomainEvent(new CampaignBudgetExhaustedDomainEvent(
                Id,
                StoreId,
                DailyBudget.BudgetDate,
                DailyBudget.Limit,
                timeProvider));
        }

        return Result.Success();
    }

    public Result ResetDailyBudget(DateOnly newDate, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status == CampaignStatus.Ended)
        {
            return CampaignErrors.InvalidStatusTransition;
        }

        DailyBudget = DailyBudget.ResetForDate(newDate);
        UpdatedAt = timeProvider.GetUtcNow();

        if (Status == CampaignStatus.BudgetExhausted)
        {
            Status = CampaignStatus.Active;
            RaiseDomainEvent(new CampaignActivatedDomainEvent(Id, StoreId, timeProvider));
        }

        return Result.Success();
    }
}
