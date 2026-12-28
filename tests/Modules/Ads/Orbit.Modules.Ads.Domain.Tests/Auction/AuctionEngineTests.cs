using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Domain.Auction;
using Orbit.Modules.Ads.Domain.Auction.Events;
using Orbit.Modules.Ads.Domain.Campaigns;

namespace Orbit.Modules.Ads.Domain.Tests.Auction;

public sealed class AuctionEngineTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly byte[] SigningKey = Enumerable.Range(1, 32).Select(static i => (byte)i).ToArray();
    private static readonly byte[] AlternateKey = Enumerable.Range(33, 32).Select(static i => (byte)i).ToArray();
    private static readonly TimeSpan DefaultTtl = TimeSpan.FromMinutes(15);

    private static AuctionCandidate MakeCandidate(
        decimal bidMajor,
        decimal quality,
        Currency? currency = null,
        CampaignId? campaignId = null,
        FakeTimeProvider? clock = null)
    {
        Currency curr = currency ?? Currency.Egp;
        FakeTimeProvider time = clock ?? new FakeTimeProvider(BaseTime);
        return new AuctionCandidate(
            campaignId ?? CampaignId.New(time),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Bid.Create(Money.FromMajorUnits(bidMajor, curr).Value).Value,
            QualityScore.Create(quality).Value);
    }

    private static AuctionEngine CreateEngine(FakeTimeProvider clock, byte[]? key = null) =>
        new(new HmacClickTokenSigner(key ?? SigningKey), clock);

    [Fact]
    public void Run_SpecAcceptanceCase_A_WinsPaying189AndTopKReturnSignedTokens()
    {
        FakeTimeProvider clock = new(BaseTime);
        HmacClickTokenSigner signer = new(SigningKey);
        AuctionEngine engine = new(signer, clock);

        AuctionCandidate a = MakeCandidate(2.00m, 0.8m, clock: clock);
        AuctionCandidate b = MakeCandidate(1.50m, 1.0m, clock: clock);
        AuctionCandidate c = MakeCandidate(3.00m, 0.4m, clock: clock);

        Result<AuctionResult> result = engine.Run(new AuctionRequest([c, a, b], SlotCount: 3, DefaultTtl));

        Assert.True(result.IsSuccess);
        AuctionResult auction = result.Value;
        Assert.NotEqual(Guid.Empty, auction.AuctionId);
        Assert.Equal(BaseTime, auction.ExecutedAt);
        Assert.Equal(3, auction.Winners.Count);
        Assert.Equal(3, auction.DomainEvents.Count);

        AuctionWinner first = auction.Winners[0];
        Assert.Equal(1, first.SlotPosition);
        Assert.Equal(a.CampaignId, first.CampaignId);
        Assert.Equal(1.60m, first.RankScore);
        Assert.Equal(189L, first.ClickPrice.MinorUnits);
        Assert.Equal(1.89m, first.ClickPrice.Amount);
        Assert.Equal(BaseTime.Add(DefaultTtl), first.TokenExpiresAt);

        AuctionWinner second = auction.Winners[1];
        Assert.Equal(2, second.SlotPosition);
        Assert.Equal(b.CampaignId, second.CampaignId);
        Assert.Equal(1.50m, second.RankScore);
        Assert.Equal(121L, second.ClickPrice.MinorUnits);

        AuctionWinner third = auction.Winners[2];
        Assert.Equal(3, third.SlotPosition);
        Assert.Equal(c.CampaignId, third.CampaignId);
        Assert.Equal(1.20m, third.RankScore);
        Assert.Equal(1L, third.ClickPrice.MinorUnits);

        foreach (AuctionWinner winner in auction.Winners)
        {
            Result<ClickTokenPayload> verified = signer.Verify(winner.ClickToken, BaseTime.AddMinutes(5));
            Assert.True(verified.IsSuccess);
            Assert.Equal(auction.AuctionId, verified.Value.AuctionId);
            Assert.Equal(winner.CampaignId, verified.Value.CampaignId);
            Assert.Equal(winner.StoreId, verified.Value.StoreId);
            Assert.Equal(winner.ProductId, verified.Value.ProductId);
            Assert.Equal(winner.SlotPosition, verified.Value.SlotPosition);
            Assert.Equal(winner.ClickPrice, verified.Value.ClickPrice);
            Assert.Equal(BaseTime, verified.Value.IssuedAt);
            Assert.Equal(winner.TokenExpiresAt, verified.Value.ExpiresAt);
        }

        AdImpressionServedDomainEvent firstEvent = auction.DomainEvents[0];
        Assert.Equal(auction.AuctionId, firstEvent.AuctionId);
        Assert.Equal(a.CampaignId, firstEvent.CampaignId);
        Assert.Equal(1, firstEvent.SlotPosition);
        Assert.Equal(first.ClickPrice, firstEvent.ClickPrice);
    }

    [Fact]
    public void Run_WhenSlotCountLessThanCandidates_ReturnsTopKAndPricesLastSlotOffNextRunnerUp()
    {
        FakeTimeProvider clock = new(BaseTime);
        AuctionEngine engine = CreateEngine(clock);

        AuctionCandidate a = MakeCandidate(2.00m, 0.8m, clock: clock);
        AuctionCandidate b = MakeCandidate(1.50m, 1.0m, clock: clock);
        AuctionCandidate c = MakeCandidate(3.00m, 0.4m, clock: clock);

        Result<AuctionResult> result = engine.Run(new AuctionRequest([a, b, c], SlotCount: 2, DefaultTtl));

        Assert.True(result.IsSuccess);
        Assert.Equal(2, result.Value.Winners.Count);
        Assert.Equal(189L, result.Value.Winners[0].ClickPrice.MinorUnits);
        Assert.Equal(121L, result.Value.Winners[1].ClickPrice.MinorUnits);
    }

    [Fact]
    public void Run_WithRankTie_BreaksDeterministicallyAndCapsPriceAtWinnersMaxBid()
    {
        FakeTimeProvider clock = new(BaseTime);
        AuctionEngine engine = CreateEngine(clock);

        CampaignId lowId = CampaignId.From(Guid.Parse("00000000-0000-7000-8000-000000000001"));
        CampaignId highId = CampaignId.From(Guid.Parse("00000000-0000-7000-8000-000000000002"));
        AuctionCandidate higherQuality = MakeCandidate(1.60m, 1.0m, campaignId: highId);
        AuctionCandidate lowerQuality = MakeCandidate(2.00m, 0.8m, campaignId: lowId);

        Result<AuctionResult> result = engine.Run(new AuctionRequest([lowerQuality, higherQuality], SlotCount: 2, DefaultTtl));

        Assert.True(result.IsSuccess);
        Assert.Equal(higherQuality.CampaignId, result.Value.Winners[0].CampaignId);
        Assert.Equal(160L, result.Value.Winners[0].ClickPrice.MinorUnits);
        Assert.Equal(lowerQuality.CampaignId, result.Value.Winners[1].CampaignId);

        AuctionCandidate sameA = MakeCandidate(2.00m, 0.8m, campaignId: lowId);
        AuctionCandidate sameB = MakeCandidate(2.00m, 0.8m, campaignId: highId);
        Result<AuctionResult> identicalTie = engine.Run(new AuctionRequest([sameB, sameA], SlotCount: 2, DefaultTtl));

        Assert.True(identicalTie.IsSuccess);
        Assert.Equal(lowId, identicalTie.Value.Winners[0].CampaignId);
        Assert.Equal(200L, identicalTie.Value.Winners[0].ClickPrice.MinorUnits);
    }

    [Fact]
    public void Run_WithThreeDecimalCurrency_CalculatesMinorUnitSecondPrice()
    {
        FakeTimeProvider clock = new(BaseTime);
        AuctionEngine engine = CreateEngine(clock);

        AuctionCandidate a = MakeCandidate(2.000m, 0.8m, Currency.Kwd, clock: clock);
        AuctionCandidate b = MakeCandidate(1.500m, 1.0m, Currency.Kwd, clock: clock);

        Result<AuctionResult> result = engine.Run(new AuctionRequest([a, b], SlotCount: 2, DefaultTtl));

        Assert.True(result.IsSuccess);
        Assert.Equal(Currency.Kwd, result.Value.Winners[0].ClickPrice.Currency);
        Assert.Equal(1876L, result.Value.Winners[0].ClickPrice.MinorUnits);
        Assert.Equal(1L, result.Value.Winners[1].ClickPrice.MinorUnits);
    }

    [Fact]
    public void Run_WithReservePrice_FiltersBelowReserveAndAppliesFloor()
    {
        FakeTimeProvider clock = new(BaseTime);
        AuctionEngine engine = CreateEngine(clock);

        AuctionCandidate belowReserve = MakeCandidate(0.40m, 1.0m, clock: clock);
        AuctionCandidate aboveReserve = MakeCandidate(1.00m, 0.9m, clock: clock);
        Money reserve = Money.FromMajorUnits(0.50m, Currency.Egp).Value;

        Result<AuctionResult> result = engine.Run(new AuctionRequest([belowReserve, aboveReserve], SlotCount: 3, DefaultTtl, reserve));

        Assert.True(result.IsSuccess);
        Assert.Single(result.Value.Winners);
        Assert.Equal(aboveReserve.CampaignId, result.Value.Winners[0].CampaignId);
        Assert.Equal(50L, result.Value.Winners[0].ClickPrice.MinorUnits);
    }

    [Fact]
    public void Run_WithEmptyCandidates_ReturnsEmptyWinners()
    {
        FakeTimeProvider clock = new(BaseTime);
        AuctionEngine engine = CreateEngine(clock);

        Result<AuctionResult> result = engine.Run(new AuctionRequest([], SlotCount: 3, DefaultTtl));

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value.Winners);
        Assert.Empty(result.Value.DomainEvents);
    }

    [Fact]
    public void Run_WithInvalidRequestOrCandidates_ReturnsExpectedErrors()
    {
        FakeTimeProvider clock = new(BaseTime);
        AuctionEngine engine = CreateEngine(clock);
        AuctionCandidate egp = MakeCandidate(1.00m, 0.8m, Currency.Egp, clock: clock);
        AuctionCandidate sar = MakeCandidate(1.00m, 0.8m, Currency.Sar, clock: clock);

        Assert.Equal(AuctionErrors.InvalidSlotCount, engine.Run(new AuctionRequest([egp], 0, DefaultTtl)).Error);
        Assert.Equal(AuctionErrors.InvalidTokenTtl, engine.Run(new AuctionRequest([egp], 1, TimeSpan.Zero)).Error);
        Assert.Equal(AuctionErrors.InvalidReservePrice, engine.Run(new AuctionRequest([egp], 1, DefaultTtl, Money.Zero(Currency.Egp))).Error);
        Assert.Equal(AuctionErrors.CurrencyMismatch, engine.Run(new AuctionRequest([egp, sar], 2, DefaultTtl)).Error);
        Assert.Equal(
            AuctionErrors.CurrencyMismatch,
            engine.Run(new AuctionRequest([egp], 1, DefaultTtl, Money.FromMajorUnits(0.50m, Currency.Sar).Value)).Error);
        Assert.Equal(
            AuctionErrors.DuplicateCandidate,
            engine.Run(new AuctionRequest([egp, MakeCandidate(2.00m, 0.5m, campaignId: egp.CampaignId)], 2, DefaultTtl)).Error);
    }

    [Fact]
    public void QualityScore_CreateAndCompute_EnforcesBoundsAndWeights()
    {
        Assert.Equal(AuctionErrors.InvalidQualityScore, QualityScore.Create(0m).Error);
        Assert.Equal(AuctionErrors.InvalidQualityScore, QualityScore.Create(-0.1m).Error);
        Assert.Equal(AuctionErrors.InvalidQualityScore, QualityScore.Create(1.01m).Error);
        Assert.Equal(0.8m, QualityScore.Create(0.8m).Value.Value);

        Result<QualityScoreSignals> validSignals = QualityScoreSignals.Create(0.9m, 0.8m, 0.5m, 1.0m);
        Assert.True(validSignals.IsSuccess);
        Result<QualityScore> computed = QualityScore.Compute(validSignals.Value);
        Assert.True(computed.IsSuccess);
        Assert.Equal(0.7950m, computed.Value.Value);

        Result<QualityScore> floorClamped = QualityScore.Compute(QualityScoreSignals.Create(0m, 0m, 0m, 0m).Value);
        Assert.True(floorClamped.IsSuccess);
        Assert.Equal(QualityScore.MinValue, floorClamped.Value.Value);

        Assert.Equal(AuctionErrors.InvalidQualitySignal, QualityScoreSignals.Create(-0.01m, 0.5m, 0.5m, 1m).Error);
        Assert.Equal(AuctionErrors.InvalidQualitySignal, QualityScoreSignals.Create(0.5m, 1.1m, 0.5m, 1m).Error);
        Assert.Equal(AuctionErrors.InvalidQualityWeights, QualityScoreWeights.Create(0.5m, 0.5m, 0.5m, 0.5m).Error);
        Assert.Equal(AuctionErrors.InvalidQualityWeights, QualityScoreWeights.Create(-0.1m, 0.5m, 0.3m, 0.3m).Error);
    }

    [Fact]
    public void ClickTokenSigner_RejectsExpiredTamperedWrongKeyMalformedAndShortKey()
    {
        Assert.Throws<ArgumentException>(() => new HmacClickTokenSigner(new byte[16]));

        FakeTimeProvider clock = new(BaseTime);
        HmacClickTokenSigner signer = new(SigningKey);
        HmacClickTokenSigner otherSigner = new(AlternateKey);
        ClickTokenPayload payload = new(
            Guid.CreateVersion7(),
            CampaignId.New(clock),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            1,
            Money.FromMajorUnits(1.89m, Currency.Egp).Value,
            BaseTime,
            BaseTime.AddMinutes(10));

        string token = signer.Sign(payload);
        string[] parts = token.Split('.');
        Assert.Equal(2, parts.Length);

        Assert.True(signer.Verify(token, BaseTime.AddMinutes(9)).IsSuccess);
        Assert.Equal(AuctionErrors.ExpiredClickToken, signer.Verify(token, BaseTime.AddMinutes(10)).Error);
        Assert.Equal(AuctionErrors.ExpiredClickToken, signer.Verify(token, BaseTime.AddMinutes(11)).Error);
        Assert.Equal(AuctionErrors.InvalidClickToken, otherSigner.Verify(token, BaseTime.AddMinutes(1)).Error);

        char flipped = parts[0][0] == 'A' ? 'B' : 'A';
        string tamperedPayload = $"{flipped}{parts[0][1..]}.{parts[1]}";
        Assert.Equal(AuctionErrors.InvalidClickToken, signer.Verify(tamperedPayload, BaseTime.AddMinutes(1)).Error);

        char flippedSig = parts[1][0] == 'A' ? 'B' : 'A';
        string tamperedSig = $"{parts[0]}.{flippedSig}{parts[1][1..]}";
        Assert.Equal(AuctionErrors.InvalidClickToken, signer.Verify(tamperedSig, BaseTime.AddMinutes(1)).Error);

        Assert.Equal(AuctionErrors.InvalidClickToken, signer.Verify(string.Empty, BaseTime).Error);
        Assert.Equal(AuctionErrors.InvalidClickToken, signer.Verify("not-a-token", BaseTime).Error);
        Assert.Equal(AuctionErrors.InvalidClickToken, signer.Verify("a.b.c", BaseTime).Error);
        Assert.Equal(AuctionErrors.InvalidClickToken, signer.Verify($"{parts[0]}.AAAA", BaseTime).Error);
        Assert.Equal(AuctionErrors.InvalidClickToken, signer.Verify("!!!.@@@", BaseTime).Error);

        ClickTokenPayload invalidExpiryPayload = payload with { ExpiresAt = BaseTime };
        string invalidExpiryToken = signer.Sign(invalidExpiryPayload);
        Assert.Equal(AuctionErrors.InvalidClickToken, signer.Verify(invalidExpiryToken, BaseTime.AddMinutes(-1)).Error);

        string badCurrencyRaw = System.Buffers.Text.Base64Url.EncodeToString(
            System.Text.Encoding.UTF8.GetBytes($"v1|{payload.AuctionId:N}|{payload.CampaignId.Value:N}|{payload.StoreId:N}|{payload.ProductId:N}|1|100|ZZZ|{BaseTime.ToUnixTimeSeconds()}|{BaseTime.AddMinutes(5).ToUnixTimeSeconds()}"));
        byte[] badCurrencySig = System.Security.Cryptography.HMACSHA256.HashData(SigningKey, System.Text.Encoding.ASCII.GetBytes(badCurrencyRaw));
        string badCurrencyToken = $"{badCurrencyRaw}.{System.Buffers.Text.Base64Url.EncodeToString(badCurrencySig)}";
        Assert.Equal(AuctionErrors.InvalidClickToken, signer.Verify(badCurrencyToken, BaseTime).Error);
    }
}
