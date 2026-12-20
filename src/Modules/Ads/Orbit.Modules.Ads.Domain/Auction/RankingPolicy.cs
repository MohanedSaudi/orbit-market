using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Domain.Campaigns;

namespace Orbit.Modules.Ads.Domain.Auction;

internal sealed record AuctionCandidate(
    CampaignId CampaignId,
    Guid StoreId,
    Guid ProductId,
    Bid Bid,
    QualityScore QualityScore);

internal sealed record RankedCandidate(
    AuctionCandidate Candidate,
    decimal RankScore,
    decimal RankMinorUnits);

internal static class RankingPolicy
{
    public static Result<IReadOnlyList<RankedCandidate>> Rank(
        IReadOnlyList<AuctionCandidate> candidates,
        Money? reservePrice = null)
    {
        ArgumentNullException.ThrowIfNull(candidates);

        if (reservePrice is not null && reservePrice.MinorUnits <= 0)
        {
            return AuctionErrors.InvalidReservePrice;
        }

        if (candidates.Count == 0)
        {
            return Result.Success<IReadOnlyList<RankedCandidate>>([]);
        }

        Currency expectedCurrency = reservePrice?.Currency ?? candidates[0].Bid.Currency;
        HashSet<CampaignId> seen = [];
        List<RankedCandidate> eligible = new(candidates.Count);

        foreach (AuctionCandidate candidate in candidates)
        {
            ArgumentNullException.ThrowIfNull(candidate);

            if (candidate.Bid.Currency != expectedCurrency)
            {
                return AuctionErrors.CurrencyMismatch;
            }

            if (!seen.Add(candidate.CampaignId))
            {
                return AuctionErrors.DuplicateCandidate;
            }

            if (reservePrice is not null && candidate.Bid.MaxCpcMinorUnits < reservePrice.MinorUnits)
            {
                continue;
            }

            decimal rankScore = candidate.Bid.MaxCpc.Amount * candidate.QualityScore.Value;
            decimal rankMinorUnits = candidate.Bid.MaxCpcMinorUnits * candidate.QualityScore.Value;
            eligible.Add(new RankedCandidate(candidate, rankScore, rankMinorUnits));
        }

        eligible.Sort(static (left, right) =>
        {
            int byRank = right.RankMinorUnits.CompareTo(left.RankMinorUnits);
            if (byRank != 0)
            {
                return byRank;
            }

            int byQuality = right.Candidate.QualityScore.Value.CompareTo(left.Candidate.QualityScore.Value);
            return byQuality != 0
                ? byQuality
                : left.Candidate.CampaignId.Value.CompareTo(right.Candidate.CampaignId.Value);
        });

        return Result.Success<IReadOnlyList<RankedCandidate>>(eligible);
    }
}
