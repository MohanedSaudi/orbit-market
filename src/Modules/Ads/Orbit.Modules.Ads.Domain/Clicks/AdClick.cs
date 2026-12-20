using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Domain.Auction;
using Orbit.Modules.Ads.Domain.Campaigns;
using Orbit.Modules.Ads.Domain.Clicks.Events;

namespace Orbit.Modules.Ads.Domain.Clicks;

internal sealed class AdClick : AggregateRoot<AdClickId>
{
    public const int MaxSessionIdLength = 128;
    public const int MaxIpHashLength = 128;
    public const int MaxInvalidReasonLength = 128;

    private AdClick(
        AdClickId id,
        Guid auctionId,
        CampaignId campaignId,
        Guid storeId,
        Guid productId,
        int slotPosition,
        string sessionId,
        string? ipHash,
        ClickValidity validity,
        string? invalidReason,
        Money chargedAmount,
        DateTimeOffset occurredAt)
        : base(id)
    {
        AuctionId = auctionId;
        CampaignId = campaignId;
        StoreId = storeId;
        ProductId = productId;
        SlotPosition = slotPosition;
        SessionId = sessionId;
        IpHash = ipHash;
        Validity = validity;
        InvalidReason = invalidReason;
        ChargedAmount = chargedAmount;
        OccurredAt = occurredAt;
    }

    private AdClick()
    {
        CampaignId = null!;
        SessionId = string.Empty;
        ChargedAmount = null!;
    }

    public Guid AuctionId { get; private init; }

    public CampaignId CampaignId { get; private init; }

    public Guid StoreId { get; private init; }

    public Guid ProductId { get; private init; }

    public int SlotPosition { get; private init; }

    public string SessionId { get; private init; }

    public string? IpHash { get; private init; }

    public ClickValidity Validity { get; private init; }

    public string? InvalidReason { get; private init; }

    public Money ChargedAmount { get; private init; }

    public DateTimeOffset OccurredAt { get; private init; }

    public Guid? SettlementBatchId { get; private set; }

    public DateTimeOffset? SettledAt { get; private set; }

    public static Result<AdClick> CreateCharged(
        ClickTokenPayload payload,
        string sessionId,
        string? ipHash,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentNullException.ThrowIfNull(timeProvider);

        string trimmedSession = (sessionId ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmedSession) || trimmedSession.Length > MaxSessionIdLength)
        {
            return ClickErrors.InvalidSessionId;
        }

        if (payload.ClickPrice.MinorUnits <= 0)
        {
            return ClickErrors.InvalidClickAmount;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        AdClick click = new(
            AdClickId.New(timeProvider),
            payload.AuctionId,
            payload.CampaignId,
            payload.StoreId,
            payload.ProductId,
            payload.SlotPosition,
            trimmedSession,
            NormalizeOptional(ipHash, MaxIpHashLength),
            ClickValidity.Valid,
            invalidReason: null,
            payload.ClickPrice,
            now);

        click.RaiseDomainEvent(new AdClickChargedDomainEvent(
            click.Id,
            click.AuctionId,
            click.CampaignId,
            click.StoreId,
            click.ProductId,
            click.SlotPosition,
            click.ChargedAmount,
            timeProvider));

        return Result.Success(click);
    }

    public static Result<AdClick> CreateInvalid(
        ClickTokenPayload payload,
        string sessionId,
        string? ipHash,
        ClickValidity validity,
        string reason,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentNullException.ThrowIfNull(timeProvider);

        string trimmedSession = (sessionId ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmedSession) || trimmedSession.Length > MaxSessionIdLength)
        {
            return ClickErrors.InvalidSessionId;
        }

        string trimmedReason = (reason ?? string.Empty).Trim();
        if (validity == ClickValidity.Valid
            || string.IsNullOrWhiteSpace(trimmedReason)
            || trimmedReason.Length > MaxInvalidReasonLength)
        {
            return ClickErrors.InvalidDiscardReason;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        AdClick click = new(
            AdClickId.New(timeProvider),
            payload.AuctionId,
            payload.CampaignId,
            payload.StoreId,
            payload.ProductId,
            payload.SlotPosition,
            trimmedSession,
            NormalizeOptional(ipHash, MaxIpHashLength),
            validity,
            trimmedReason,
            Money.Zero(payload.ClickPrice.Currency),
            now);

        click.RaiseDomainEvent(new InvalidClickDiscardedDomainEvent(
            click.Id,
            click.AuctionId,
            click.CampaignId,
            click.StoreId,
            click.ProductId,
            trimmedReason,
            timeProvider));

        return Result.Success(click);
    }

    private static string? NormalizeOptional(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}
