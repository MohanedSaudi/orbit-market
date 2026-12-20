using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Domain.Auction;
using Orbit.Modules.Ads.Domain.Campaigns;
using Orbit.Modules.Ads.Domain.Clicks;
using Orbit.Modules.Ads.Domain.Clicks.Events;

namespace Orbit.Modules.Ads.Domain.Tests.Clicks;

public sealed class AdClickTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);

    private static ClickTokenPayload SamplePayload(FakeTimeProvider clock, long priceMinor = 189L) =>
        new(
            Guid.CreateVersion7(clock.GetUtcNow()),
            CampaignId.New(clock),
            Guid.CreateVersion7(clock.GetUtcNow()),
            Guid.CreateVersion7(clock.GetUtcNow()),
            SlotPosition: 1,
            Money.FromMinorUnits(priceMinor, Currency.Egp).Value,
            clock.GetUtcNow().AddSeconds(-10),
            clock.GetUtcNow().AddMinutes(10));

    [Fact]
    public void CreateCharged_ValidInputs_CreatesValidClickAndRaisesAdClickChargedEvent()
    {
        FakeTimeProvider clock = new(BaseTime);
        ClickTokenPayload payload = SamplePayload(clock, 250L);

        Result<AdClick> result = AdClick.CreateCharged(payload, "  sess-abc-123  ", "iphash-1", clock);

        Assert.True(result.IsSuccess);
        AdClick click = result.Value;
        Assert.Equal(payload.AuctionId, click.AuctionId);
        Assert.Equal(payload.CampaignId, click.CampaignId);
        Assert.Equal(payload.StoreId, click.StoreId);
        Assert.Equal(payload.ProductId, click.ProductId);
        Assert.Equal(payload.SlotPosition, click.SlotPosition);
        Assert.Equal("sess-abc-123", click.SessionId);
        Assert.Equal("iphash-1", click.IpHash);
        Assert.Equal(ClickValidity.Valid, click.Validity);
        Assert.Null(click.InvalidReason);
        Assert.Equal(payload.ClickPrice, click.ChargedAmount);
        Assert.Equal(BaseTime, click.OccurredAt);
        Assert.Null(click.SettlementBatchId);
        Assert.Null(click.SettledAt);

        AdClickChargedDomainEvent domainEvent = Assert.Single(click.DomainEvents.OfType<AdClickChargedDomainEvent>());
        Assert.Equal(click.Id, domainEvent.ClickId);
        Assert.Equal(payload.CampaignId, domainEvent.CampaignId);
        Assert.Equal(payload.StoreId, domainEvent.StoreId);
        Assert.Equal(payload.ClickPrice, domainEvent.ChargedAmount);
    }

    [Fact]
    public void CreateCharged_BlankSessionId_ReturnsInvalidSessionIdError()
    {
        FakeTimeProvider clock = new(BaseTime);
        ClickTokenPayload payload = SamplePayload(clock);

        Result<AdClick> result = AdClick.CreateCharged(payload, "   ", null, clock);

        Assert.True(result.IsFailure);
        Assert.Equal(ClickErrors.InvalidSessionId, result.Error);
    }

    [Fact]
    public void CreateInvalid_DuplicateSession_SetsZeroChargeAndRaisesInvalidClickDiscardedEvent()
    {
        FakeTimeProvider clock = new(BaseTime);
        ClickTokenPayload payload = SamplePayload(clock, 300L);

        Result<AdClick> result = AdClick.CreateInvalid(
            payload,
            "sess-dup",
            "iphash-2",
            ClickValidity.DuplicateSession,
            "duplicate_session_within_window",
            clock);

        Assert.True(result.IsSuccess);
        AdClick click = result.Value;
        Assert.Equal(ClickValidity.DuplicateSession, click.Validity);
        Assert.Equal("duplicate_session_within_window", click.InvalidReason);
        Assert.Equal(0L, click.ChargedAmount.MinorUnits);
        Assert.Equal(Currency.Egp, click.ChargedAmount.Currency);

        InvalidClickDiscardedDomainEvent domainEvent = Assert.Single(
            click.DomainEvents.OfType<InvalidClickDiscardedDomainEvent>());
        Assert.Equal(click.Id, domainEvent.ClickId);
        Assert.Equal(payload.CampaignId, domainEvent.CampaignId);
        Assert.Equal("duplicate_session_within_window", domainEvent.Reason);
    }

    [Fact]
    public void CreateInvalid_WithValidEnumOrEmptyReason_ReturnsFailure()
    {
        FakeTimeProvider clock = new(BaseTime);
        ClickTokenPayload payload = SamplePayload(clock);

        Result<AdClick> badValidity = AdClick.CreateInvalid(payload, "s1", null, ClickValidity.Valid, "reason", clock);
        Result<AdClick> badReason = AdClick.CreateInvalid(payload, "s1", null, ClickValidity.Bot, "  ", clock);

        Assert.True(badValidity.IsFailure);
        Assert.Equal(ClickErrors.InvalidDiscardReason, badValidity.Error);
        Assert.True(badReason.IsFailure);
        Assert.Equal(ClickErrors.InvalidDiscardReason, badReason.Error);
    }

    [Fact]
    public void ClickDeduplicationPolicy_BuildsDeterministicKeysAndValidatesWindow()
    {
        FakeTimeProvider clock = new(BaseTime);
        CampaignId campaignA = CampaignId.New(clock);
        CampaignId campaignB = CampaignId.New(clock);
        Guid productA = Guid.CreateVersion7(BaseTime);
        Guid productB = Guid.CreateVersion7(BaseTime);

        ClickDeduplicationPolicy policy = new(TimeSpan.FromMinutes(15));

        string key1 = ClickDeduplicationPolicy.BuildKey("  Session-42 ", campaignA, productA);
        string key2 = ClickDeduplicationPolicy.BuildKey("session-42", campaignA, productA);
        string keyDiffSession = ClickDeduplicationPolicy.BuildKey("session-99", campaignA, productA);
        string keyDiffCampaign = ClickDeduplicationPolicy.BuildKey("session-42", campaignB, productA);
        string keyDiffProduct = ClickDeduplicationPolicy.BuildKey("session-42", campaignA, productB);

        Assert.Equal(64, key1.Length);
        Assert.Equal(key1, key2);
        Assert.NotEqual(key1, keyDiffSession);
        Assert.NotEqual(key1, keyDiffCampaign);
        Assert.NotEqual(key1, keyDiffProduct);
        Assert.Equal(BaseTime.AddMinutes(15), policy.ComputeExpiresAt(BaseTime));

        Assert.Throws<ArgumentOutOfRangeException>(() => new ClickDeduplicationPolicy(TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ClickDeduplicationPolicy(TimeSpan.FromSeconds(-1)));
    }
}
