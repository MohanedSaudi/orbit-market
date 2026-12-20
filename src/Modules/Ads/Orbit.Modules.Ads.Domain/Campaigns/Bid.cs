using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ads.Domain.Campaigns;

internal sealed record Bid
{
    private Bid(long maxCpcMinorUnits, Currency currency)
    {
        MaxCpcMinorUnits = maxCpcMinorUnits;
        Currency = currency;
    }

    private Bid()
    {
        Currency = null!;
    }

    public long MaxCpcMinorUnits { get; private init; }

    public Currency Currency { get; private init; }

    public Money MaxCpc => Money.FromMinorUnits(MaxCpcMinorUnits, Currency).Value;

    public static Result<Bid> Create(Money maxCpc)
    {
        ArgumentNullException.ThrowIfNull(maxCpc);

        if (maxCpc.MinorUnits <= 0)
        {
            return CampaignErrors.NonPositiveBid;
        }

        return Result.Success(new Bid(maxCpc.MinorUnits, maxCpc.Currency));
    }
}
