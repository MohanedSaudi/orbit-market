using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ads.Domain.Auction;

internal static class SecondPricePolicy
{
    public static Money CalculatePrice(
        RankedCandidate winner,
        RankedCandidate? nextRunnerUp,
        Money? reservePrice = null)
    {
        ArgumentNullException.ThrowIfNull(winner);

        Currency currency = winner.Candidate.Bid.Currency;
        long maxBidMinor = winner.Candidate.Bid.MaxCpcMinorUnits;
        long floorMinor = reservePrice?.MinorUnits ?? 1L;

        long priceMinor;
        if (nextRunnerUp is null)
        {
            priceMinor = Math.Min(maxBidMinor, floorMinor);
        }
        else
        {
            decimal rawMinor = (nextRunnerUp.RankMinorUnits / winner.Candidate.QualityScore.Value) + 1m;
            long computedMinor = Money.RoundHalfUp(rawMinor);
            priceMinor = Math.Clamp(computedMinor, Math.Min(floorMinor, maxBidMinor), maxBidMinor);
        }

        return Money.FromMinorUnits(priceMinor, currency).Value;
    }
}
