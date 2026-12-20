using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Domain.Campaigns;

namespace Orbit.Modules.Ads.Domain.Auction;

internal sealed record QualityScore
{
    public const decimal MinValue = 0.01m;
    public const decimal MaxValue = 1.00m;

    private QualityScore(decimal value) => Value = value;

    public decimal Value { get; }

    public static Result<QualityScore> Create(decimal value) =>
        value <= 0m || value > MaxValue
            ? AuctionErrors.InvalidQualityScore
            : Result.Success(new QualityScore(value));

    public static Result<QualityScore> Compute(QualityScoreSignals signals, QualityScoreWeights? weights = null)
    {
        ArgumentNullException.ThrowIfNull(signals);
        QualityScoreWeights w = weights ?? QualityScoreWeights.Default;
        decimal raw =
            (signals.Relevance * w.Relevance) +
            (signals.Rating * w.Rating) +
            (signals.ConversionRate * w.ConversionRate) +
            (signals.StockAvailability * w.StockAvailability);

        decimal clamped = Math.Clamp(Math.Round(raw, 4, MidpointRounding.AwayFromZero), MinValue, MaxValue);
        return Result.Success(new QualityScore(clamped));
    }
}

internal sealed record QualityScoreSignals
{
    private QualityScoreSignals(decimal relevance, decimal rating, decimal conversionRate, decimal stockAvailability)
    {
        Relevance = relevance;
        Rating = rating;
        ConversionRate = conversionRate;
        StockAvailability = stockAvailability;
    }

    public decimal Relevance { get; }
    public decimal Rating { get; }
    public decimal ConversionRate { get; }
    public decimal StockAvailability { get; }

    public static Result<QualityScoreSignals> Create(
        decimal relevance,
        decimal rating,
        decimal conversionRate,
        decimal stockAvailability) =>
        IsUnit(relevance) && IsUnit(rating) && IsUnit(conversionRate) && IsUnit(stockAvailability)
            ? Result.Success(new QualityScoreSignals(relevance, rating, conversionRate, stockAvailability))
            : AuctionErrors.InvalidQualitySignal;

    private static bool IsUnit(decimal v) => v is >= 0m and <= 1m;
}

internal sealed record QualityScoreWeights
{
    public static readonly QualityScoreWeights Default = new(0.40m, 0.20m, 0.25m, 0.15m);

    private QualityScoreWeights(decimal relevance, decimal rating, decimal conversionRate, decimal stockAvailability)
    {
        Relevance = relevance;
        Rating = rating;
        ConversionRate = conversionRate;
        StockAvailability = stockAvailability;
    }

    public decimal Relevance { get; }
    public decimal Rating { get; }
    public decimal ConversionRate { get; }
    public decimal StockAvailability { get; }

    public static Result<QualityScoreWeights> Create(
        decimal relevance,
        decimal rating,
        decimal conversionRate,
        decimal stockAvailability)
    {
        if (relevance < 0m || rating < 0m || conversionRate < 0m || stockAvailability < 0m)
        {
            return AuctionErrors.InvalidQualityWeights;
        }

        if (relevance + rating + conversionRate + stockAvailability != 1.0m)
        {
            return AuctionErrors.InvalidQualityWeights;
        }

        return Result.Success(new QualityScoreWeights(relevance, rating, conversionRate, stockAvailability));
    }
}

internal sealed record CampaignQualityInput(
    CampaignId CampaignId,
    Guid ProductId,
    decimal Relevance,
    decimal Rating,
    decimal ConversionRate,
    decimal StockAvailability);

internal sealed record CampaignQualityScore(
    CampaignId CampaignId,
    Guid ProductId,
    QualityScore Score,
    DateTimeOffset RefreshedAt);

internal interface IQualityScoreSignalProvider
{
    Task<IReadOnlyList<CampaignQualityInput>> GetBatchAsync(
        CampaignId? afterCampaignId,
        int batchSize,
        CancellationToken cancellationToken);
}

internal interface IQualityScoreStore
{
    Task SaveBatchAsync(IReadOnlyList<CampaignQualityScore> scores, CancellationToken cancellationToken);
}
