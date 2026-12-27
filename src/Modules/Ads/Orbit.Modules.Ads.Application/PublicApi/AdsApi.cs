using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Contracts;
using Orbit.Modules.Ads.Contracts.Dtos;
using Orbit.Modules.Ads.Domain.Auction;
using Orbit.Modules.Ads.Domain.Campaigns;

namespace Orbit.Modules.Ads.Application.PublicApi;

internal sealed partial class AdsApi(
    IAdsReadStore readStore,
    IClickTokenSigner tokenSigner,
    TimeProvider timeProvider,
    ILogger<AdsApi> logger) : IAdsApi
{
    private const decimal DefaultQualityScoreValue = 0.50m;
    private static readonly TimeSpan DefaultTokenTtl = TimeSpan.FromMinutes(15);

    public Task<AdWalletDto?> GetAdWalletAsync(Guid storeId, CancellationToken cancellationToken) =>
        storeId == Guid.Empty
            ? Task.FromResult<AdWalletDto?>(null)
            : readStore.GetWalletByStoreIdAsync(storeId, cancellationToken);

    public async Task<IReadOnlyList<PlacementBookingDto>> GetActivePlacementsAsync(
        string slotCode,
        DateTimeOffset asOf,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(slotCode))
        {
            return [];
        }

        using Activity? activity = AdsTelemetry.ActivitySource.StartActivity("ads.api.get_active_placements");
        string normalizedSlotCode = slotCode.Trim();
        activity?.SetTag("orbit.ads.slot_code", normalizedSlotCode);

        IReadOnlyList<PlacementBookingDto> placements = await readStore
            .GetActivePlacementsAsync(normalizedSlotCode, asOf.ToUniversalTime(), cancellationToken)
            .ConfigureAwait(false);

        activity?.SetTag("orbit.ads.placements_count", placements.Count);
        return placements;
    }

    public Task<CampaignDto?> GetCampaignAsync(Guid campaignId, CancellationToken cancellationToken) =>
        campaignId == Guid.Empty
            ? Task.FromResult<CampaignDto?>(null)
            : readStore.GetCampaignByIdAsync(campaignId, cancellationToken);

    public async Task<IReadOnlyList<SponsoredSlotDto>> GetSponsoredSlotsAsync(
        SponsoredSlotsRequestDto request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.MaxSlots <= 0)
        {
            return [];
        }

        using Activity? activity = AdsTelemetry.ActivitySource.StartActivity("ads.api.get_sponsored_slots");
        activity?.SetTag("orbit.ads.max_slots", request.MaxSlots);

        DateTimeOffset asOfUtc = request.AsOf.ToUniversalTime();
        IReadOnlyList<AuctionCandidateRecord> records = await readStore
            .GetActiveAuctionCandidatesAsync(request.Query, request.CategoryId, asOfUtc, cancellationToken)
            .ConfigureAwait(false);

        if (records.Count == 0)
        {
            activity?.SetTag("orbit.ads.slots_returned", 0);
            return [];
        }

        List<AuctionCandidate> candidates = BuildCandidates(records);
        if (candidates.Count == 0)
        {
            activity?.SetTag("orbit.ads.slots_returned", 0);
            return [];
        }

        AuctionEngine engine = new(tokenSigner, timeProvider);
        Result<AuctionResult> auctionResult = engine.Run(new AuctionRequest(
            candidates,
            request.MaxSlots,
            DefaultTokenTtl));

        if (auctionResult.IsFailure)
        {
            LogAuctionFailed(logger, auctionResult.Error.Code, auctionResult.Error.Description);
            activity?.SetTag("orbit.ads.auction_error", auctionResult.Error.Code);
            return [];
        }

        IReadOnlyList<SponsoredSlotDto> slots =
        [
            .. auctionResult.Value.Winners.Select(static w => new SponsoredSlotDto(
                w.CampaignId.Value,
                w.StoreId,
                w.ProductId,
                w.SlotPosition,
                w.ClickToken,
                w.TokenExpiresAt)),
        ];

        AdsTelemetry.SponsoredSlotsServed.Add(slots.Count);
        activity?.SetTag("orbit.ads.slots_returned", slots.Count);
        return slots;
    }

    private static List<AuctionCandidate> BuildCandidates(IReadOnlyList<AuctionCandidateRecord> records)
    {
        QualityScore defaultScore = QualityScore.Create(DefaultQualityScoreValue).Value;
        HashSet<Guid> seenCampaignIds = [];
        Currency? auctionCurrency = null;
        List<AuctionCandidate> candidates = new(records.Count);

        foreach (AuctionCandidateRecord record in records)
        {
            if (record.CampaignId == Guid.Empty || record.StoreId == Guid.Empty || record.MaxCpcMinorUnits <= 0)
            {
                continue;
            }

            if (!seenCampaignIds.Add(record.CampaignId))
            {
                continue;
            }

            Guid productId = record.ProductIds.FirstOrDefault(static id => id != Guid.Empty);
            if (productId == Guid.Empty)
            {
                continue;
            }

            Result<Currency> currencyResult = Currency.FromCode(record.CurrencyCode);
            if (currencyResult.IsFailure)
            {
                continue;
            }

            auctionCurrency ??= currencyResult.Value;
            if (currencyResult.Value != auctionCurrency)
            {
                continue;
            }

            Result<Money> moneyResult = Money.FromMinorUnits(record.MaxCpcMinorUnits, currencyResult.Value);
            if (moneyResult.IsFailure)
            {
                continue;
            }

            Result<Bid> bidResult = Bid.Create(moneyResult.Value);
            if (bidResult.IsFailure)
            {
                continue;
            }

            QualityScore candidateScore = defaultScore;
            if (record.QualityScore is { } persistedScore)
            {
                Result<QualityScore> scoreResult = QualityScore.Create(persistedScore);
                if (scoreResult.IsSuccess)
                {
                    candidateScore = scoreResult.Value;
                }
            }

            candidates.Add(new AuctionCandidate(
                CampaignId.From(record.CampaignId),
                record.StoreId,
                productId,
                bidResult.Value,
                candidateScore));
        }

        return candidates;
    }

    [LoggerMessage(
        EventId = 10916,
        Level = LogLevel.Warning,
        Message = "Ads auction returned failure {ErrorCode}: {ErrorMessage}")]
    private static partial void LogAuctionFailed(
        ILogger logger,
        string errorCode,
        string errorMessage);
}
