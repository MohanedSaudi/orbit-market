using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.Modules.Ads.Contracts;
using Orbit.Modules.Ads.Contracts.Dtos;
using Orbit.Modules.Catalog.Application.Categories;
using Orbit.Modules.Catalog.Application.Products.SearchListings;

namespace Orbit.Modules.Catalog.Infrastructure.Gateways;

internal sealed class CatalogAdsGatewayOptions
{
    public const string SectionName = "Catalog:Ads";

    public TimeSpan Timeout { get; set; } = TimeSpan.FromMilliseconds(150);

    public int CircuitBreakerFailureThreshold { get; set; } = 5;

    public TimeSpan CircuitBreakerBreakDuration { get; set; } = TimeSpan.FromSeconds(30);

    public int MaxSponsoredSlotsPerPage { get; set; } = 3;

    public string? DefaultBannerSlotCode { get; set; } = "search-top";
}

/// <summary>
/// Singleton, <see cref="TimeProvider"/>-backed timeout and consecutive-failure circuit breaker
/// mirroring Ordering's <c>GatewayResiliencePolicy</c> without introducing new NuGet packages.
/// </summary>
internal sealed class AdsGatewayResiliencePolicy(
    CatalogAdsGatewayOptions options,
    TimeProvider timeProvider)
{
    private readonly Lock _gate = new();
    private int _consecutiveFailures;
    private DateTimeOffset? _openUntilUtc;

    public async Task<(bool Succeeded, T? Value)> ExecuteAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);

        if (!TryEnter(timeProvider.GetUtcNow()))
        {
            return (false, default);
        }

        using CancellationTokenSource linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (options.Timeout > TimeSpan.Zero)
        {
            linkedCts.CancelAfter(options.Timeout);
        }

        try
        {
            T result = await operation(linkedCts.Token).ConfigureAwait(false);
            RecordSuccess();
            return (true, result);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            RecordFailure(
                timeProvider.GetUtcNow(),
                Math.Max(1, options.CircuitBreakerFailureThreshold),
                options.CircuitBreakerBreakDuration > TimeSpan.Zero
                    ? options.CircuitBreakerBreakDuration
                    : TimeSpan.FromSeconds(30));
            return (false, default);
        }
    }

    private bool TryEnter(DateTimeOffset now)
    {
        lock (_gate)
        {
            return _openUntilUtc is null || now >= _openUntilUtc.Value;
        }
    }

    private void RecordSuccess()
    {
        lock (_gate)
        {
            _consecutiveFailures = 0;
            _openUntilUtc = null;
        }
    }

    private void RecordFailure(DateTimeOffset now, int threshold, TimeSpan breakDuration)
    {
        lock (_gate)
        {
            _consecutiveFailures++;
            if (_consecutiveFailures >= threshold)
            {
                _openUntilUtc = now.Add(breakDuration);
            }
        }
    }
}

internal sealed partial class AdsGateway(
    CatalogAdsGatewayOptions options,
    AdsGatewayResiliencePolicy resiliencePolicy,
    TimeProvider timeProvider,
    ILogger<AdsGateway> logger,
    IAdsApi? adsApi = null) : IAdsSponsoredSlotsGateway
{
    public async Task<SponsoredPlacementResult> GetSponsoredContentAsync(
        string? query,
        Guid? categoryId,
        string? bannerSlotCode,
        int maxSlots,
        CancellationToken cancellationToken)
    {
        if (adsApi is null)
        {
            return new SponsoredPlacementResult([], [], Degraded: true);
        }

        int effectiveCap = Math.Max(0, options.MaxSponsoredSlotsPerPage);
        int boundedSlots = Math.Clamp(maxSlots, 0, effectiveCap);
        DateTimeOffset asOf = timeProvider.GetUtcNow();
        string? effectiveBannerSlot = string.IsNullOrWhiteSpace(bannerSlotCode)
            ? options.DefaultBannerSlotCode
            : bannerSlotCode.Trim();

        using Activity? activity = CategoryTelemetry.ActivitySource.StartActivity("catalog.ads_gateway.get_sponsored_content");
        activity?.SetTag("orbit.catalog.ads.max_slots", boundedSlots);

        bool degraded = false;
        IReadOnlyList<SponsoredSlotItem> slots = [];
        if (boundedSlots > 0)
        {
            SponsoredSlotsRequestDto request = new(query, categoryId, boundedSlots, asOf);
            (bool succeeded, IReadOnlyList<SponsoredSlotDto>? rawSlots) = await resiliencePolicy
                .ExecuteAsync(ct => adsApi.GetSponsoredSlotsAsync(request, ct), cancellationToken)
                .ConfigureAwait(false);

            if (succeeded && rawSlots is not null)
            {
                slots =
                [
                    .. rawSlots
                        .OrderBy(static s => s.SlotPosition)
                        .Take(boundedSlots)
                        .Select(static s => new SponsoredSlotItem(
                            s.CampaignId,
                            s.StoreId,
                            s.ProductId,
                            s.SlotPosition,
                            s.ClickToken,
                            s.TokenExpiresAt,
                            IsSponsored: true)),
                ];
            }
            else
            {
                degraded = true;
                LogSponsoredSlotsDegraded(logger, !string.IsNullOrWhiteSpace(query), categoryId);
            }
        }

        IReadOnlyList<SponsoredBannerItem> banners = [];
        if (!degraded && !string.IsNullOrWhiteSpace(effectiveBannerSlot))
        {
            (bool bannersOk, IReadOnlyList<PlacementBookingDto>? rawPlacements) = await resiliencePolicy
                .ExecuteAsync(ct => adsApi.GetActivePlacementsAsync(effectiveBannerSlot, asOf, ct), cancellationToken)
                .ConfigureAwait(false);

            if (bannersOk && rawPlacements is not null)
            {
                banners =
                [
                    .. rawPlacements
                        .Where(p => string.Equals(p.Status, "Active", StringComparison.OrdinalIgnoreCase)
                            && p.StartsAt <= asOf
                            && p.EndsAt > asOf)
                        .Select(static p => new SponsoredBannerItem(
                            p.BookingId,
                            p.SlotId,
                            p.StoreId,
                            p.CreativeUrl,
                            p.StartsAt,
                            p.EndsAt,
                            IsSponsored: true)),
                ];
            }
            else
            {
                degraded = true;
                LogActivePlacementsDegraded(logger, effectiveBannerSlot);
            }
        }

        activity?.SetTag("orbit.catalog.ads.degraded", degraded);
        activity?.SetTag("orbit.catalog.ads.slots_returned", slots.Count);
        activity?.SetTag("orbit.catalog.ads.banners_returned", banners.Count);

        return new SponsoredPlacementResult(slots, banners, degraded);
    }

    [LoggerMessage(
        EventId = 10950,
        Level = LogLevel.Warning,
        Message = "Catalog AdsGateway degraded while fetching sponsored slots (queryPresent={HasQuery}, categoryId={CategoryId}).")]
    private static partial void LogSponsoredSlotsDegraded(
        ILogger logger,
        bool hasQuery,
        Guid? categoryId);

    [LoggerMessage(
        EventId = 10951,
        Level = LogLevel.Warning,
        Message = "Catalog AdsGateway degraded while fetching active placements for slot {SlotCode}.")]
    private static partial void LogActivePlacementsDegraded(
        ILogger logger,
        string slotCode);
}
