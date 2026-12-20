using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Domain.Auction.Events;
using Orbit.Modules.Ads.Domain.Campaigns;

namespace Orbit.Modules.Ads.Domain.Auction;

internal sealed record AuctionRequest(
    IReadOnlyList<AuctionCandidate> Candidates,
    int SlotCount,
    TimeSpan TokenTtl,
    Money? ReservePrice = null);

internal sealed record AuctionWinner(
    int SlotPosition,
    CampaignId CampaignId,
    Guid StoreId,
    Guid ProductId,
    Bid Bid,
    QualityScore QualityScore,
    decimal RankScore,
    Money ClickPrice,
    string ClickToken,
    DateTimeOffset TokenExpiresAt);

internal sealed record AuctionResult(
    Guid AuctionId,
    DateTimeOffset ExecutedAt,
    IReadOnlyList<AuctionWinner> Winners,
    IReadOnlyList<AdImpressionServedDomainEvent> DomainEvents);

internal sealed class AuctionEngine
{
    private readonly IClickTokenSigner _tokenSigner;
    private readonly TimeProvider _timeProvider;

    public AuctionEngine(IClickTokenSigner tokenSigner, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(tokenSigner);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _tokenSigner = tokenSigner;
        _timeProvider = timeProvider;
    }

    public Result<AuctionResult> Run(AuctionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.SlotCount < 1)
        {
            return AuctionErrors.InvalidSlotCount;
        }

        if (request.TokenTtl <= TimeSpan.Zero)
        {
            return AuctionErrors.InvalidTokenTtl;
        }

        Result<IReadOnlyList<RankedCandidate>> rankedResult = RankingPolicy.Rank(request.Candidates, request.ReservePrice);
        if (rankedResult.IsFailure)
        {
            return rankedResult.Error;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        Guid auctionId = Guid.CreateVersion7(now);
        DateTimeOffset expiresAt = now.Add(request.TokenTtl);
        IReadOnlyList<RankedCandidate> ranked = rankedResult.Value;
        int winnerCount = Math.Min(request.SlotCount, ranked.Count);

        AuctionWinner[] winners = new AuctionWinner[winnerCount];
        AdImpressionServedDomainEvent[] events = new AdImpressionServedDomainEvent[winnerCount];

        for (int i = 0; i < winnerCount; i++)
        {
            RankedCandidate current = ranked[i];
            RankedCandidate? nextRunnerUp = i + 1 < ranked.Count ? ranked[i + 1] : null;
            Money clickPrice = SecondPricePolicy.CalculatePrice(current, nextRunnerUp, request.ReservePrice);
            int slotPosition = i + 1;

            string token = _tokenSigner.Sign(new ClickTokenPayload(
                auctionId,
                current.Candidate.CampaignId,
                current.Candidate.StoreId,
                current.Candidate.ProductId,
                slotPosition,
                clickPrice,
                now,
                expiresAt));

            winners[i] = new AuctionWinner(
                slotPosition,
                current.Candidate.CampaignId,
                current.Candidate.StoreId,
                current.Candidate.ProductId,
                current.Candidate.Bid,
                current.Candidate.QualityScore,
                current.RankScore,
                clickPrice,
                token,
                expiresAt);

            events[i] = new AdImpressionServedDomainEvent(
                auctionId,
                current.Candidate.CampaignId,
                current.Candidate.StoreId,
                current.Candidate.ProductId,
                slotPosition,
                clickPrice,
                _timeProvider);
        }

        return Result.Success(new AuctionResult(auctionId, now, winners, events));
    }
}
