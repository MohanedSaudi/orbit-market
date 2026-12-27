using System.Data.Common;
using System.Text.Json;

using Dapper;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Contracts.Dtos;

namespace Orbit.Modules.Ads.Infrastructure.Persistence;

internal sealed class DapperAdsReadStore(IDbConnectionFactory connectionFactory) : IAdsReadStore
{
    internal const string ActiveAuctionCandidatesSql = """
        SELECT
            c.id AS CampaignId,
            c.store_id AS StoreId,
            c.bid_max_cpc_minor_units AS MaxCpcMinorUnits,
            c.bid_currency AS CurrencyCode,
            c.targeting_product_ids::text AS TargetingProductIdsJson,
            c.quality_score AS QualityScore
        FROM ads.campaigns c
        INNER JOIN ads.ad_wallets w ON w.store_id = c.store_id
        WHERE c.status = 'Active'
          AND c.daily_budget_date = @BudgetDate
          AND c.daily_budget_spent_minor_units < c.daily_budget_limit_minor_units
          AND w.balance_minor_units > 0
          AND c.bid_currency = w.balance_currency
          AND (c.schedule_starts_at IS NULL OR (c.schedule_starts_at <= @AsOfUtc AND c.schedule_ends_at > @AsOfUtc))
          AND (@CategoryIdText IS NULL OR jsonb_exists(c.targeting_category_ids, @CategoryIdText))
          AND (
              @QueryNormalized IS NULL
              OR jsonb_array_length(c.targeting_keywords) = 0
              OR EXISTS (
                  SELECT 1
                  FROM jsonb_array_elements_text(c.targeting_keywords) AS kw
                  WHERE @QueryNormalized LIKE '%' || REPLACE(REPLACE(REPLACE(LOWER(kw), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
                     OR LOWER(kw) LIKE '%' || @QueryLikePattern || '%' ESCAPE '\'
              )
          )
        ORDER BY c.bid_max_cpc_minor_units DESC, c.id ASC;
        """;

    internal const string ActivePlacementsSql = """
        SELECT
            b.id AS BookingId,
            b.slot_id AS SlotId,
            b.store_id AS StoreId,
            b.starts_at AS StartsAt,
            b.ends_at AS EndsAt,
            b.total_fee_minor_units AS TotalFeeMinorUnits,
            b.total_fee_currency AS CurrencyCode,
            b.creative_url AS CreativeUrl,
            CASE
                WHEN b.status = 'Booked' AND b.starts_at <= @AsOfUtc AND b.ends_at > @AsOfUtc THEN 'Active'
                ELSE b.status
            END AS Status
        FROM ads.placement_bookings b
        INNER JOIN ads.placement_slots s ON s.id = b.slot_id
        WHERE LOWER(s.code) = LOWER(@SlotCode)
          AND s.is_active = TRUE
          AND b.status IN ('Booked', 'Active')
          AND b.starts_at <= @AsOfUtc
          AND b.ends_at > @AsOfUtc
        ORDER BY b.starts_at ASC, b.id ASC;
        """;

    internal const string PlacementSlotsSql = """
        SELECT
            id AS SlotId,
            code AS Code,
            name_en AS NameEn,
            name_ar AS NameAr,
            daily_rate_minor_units AS DailyRateMinorUnits,
            daily_rate_currency AS CurrencyCode,
            min_duration_days AS MinDurationDays,
            max_duration_days AS MaxDurationDays,
            is_active AS IsActive
        FROM ads.placement_slots
        WHERE (NOT @ActiveOnly OR is_active = TRUE)
        ORDER BY code ASC;
        """;

    internal const string PlacementCalendarSql = """
        SELECT
            b.id AS BookingId,
            b.slot_id AS SlotId,
            b.store_id AS StoreId,
            b.starts_at AS StartsAt,
            b.ends_at AS EndsAt,
            b.total_fee_minor_units AS TotalFeeMinorUnits,
            b.total_fee_currency AS CurrencyCode,
            b.creative_url AS CreativeUrl,
            b.status AS Status
        FROM ads.placement_bookings b
        WHERE b.slot_id = @SlotId
          AND b.status IN ('Booked', 'Active')
          AND b.starts_at < @ToUtc
          AND b.ends_at > @FromUtc
        ORDER BY b.starts_at ASC, b.id ASC;
        """;

    internal const string WalletByStoreIdSql = """
        SELECT
            id AS WalletId,
            store_id AS StoreId,
            balance_minor_units AS BalanceMinorUnits,
            low_balance_threshold_minor_units AS LowBalanceThresholdMinorUnits,
            balance_currency AS CurrencyCode,
            updated_at AS UpdatedAt
        FROM ads.ad_wallets
        WHERE store_id = @StoreId
        LIMIT 1;
        """;

    internal const string RecentWalletEntriesSql = """
        SELECT
            id AS EntryId,
            wallet_id AS WalletId,
            direction AS Direction,
            kind AS Kind,
            amount_minor_units AS AmountMinorUnits,
            balance_after_minor_units AS BalanceAfterMinorUnits,
            amount_currency AS CurrencyCode,
            reference AS Reference,
            occurred_at AS OccurredAt
        FROM ads.wallet_entries
        WHERE wallet_id = @WalletId
        ORDER BY occurred_at DESC, id DESC
        LIMIT @Limit;
        """;

    internal const string CampaignByIdSql = """
        SELECT
            id AS CampaignId,
            store_id AS StoreId,
            name AS Name,
            status AS Status,
            bid_max_cpc_minor_units AS MaxCpcMinorUnits,
            daily_budget_limit_minor_units AS DailyBudgetLimitMinorUnits,
            daily_budget_spent_minor_units AS DailyBudgetSpentMinorUnits,
            daily_budget_currency AS CurrencyCode,
            daily_budget_date AS BudgetDate,
            schedule_starts_at AS ScheduleStartsAt,
            schedule_ends_at AS ScheduleEndsAt
        FROM ads.campaigns
        WHERE id = @CampaignId
        LIMIT 1;
        """;

    internal const string StoreCampaignsSql = """
        SELECT
            c.id AS CampaignId,
            c.store_id AS StoreId,
            c.name AS Name,
            c.status AS Status,
            c.bid_max_cpc_minor_units AS MaxCpcMinorUnits,
            c.daily_budget_limit_minor_units AS DailyBudgetLimitMinorUnits,
            c.daily_budget_spent_minor_units AS DailyBudgetSpentMinorUnits,
            c.daily_budget_currency AS CurrencyCode,
            c.daily_budget_date AS BudgetDate,
            c.schedule_starts_at AS ScheduleStartsAt,
            c.schedule_ends_at AS ScheduleEndsAt,
            CAST(0 AS bigint) AS Impressions,
            COALESCE(stats.clicks, 0) AS Clicks,
            COALESCE(stats.spend_minor_units, 0) AS SpendMinorUnits,
            CAST(0 AS bigint) AS Conversions,
            CAST(0 AS bigint) AS RevenueMinorUnits
        FROM ads.campaigns c
        LEFT JOIN (
            SELECT
                campaign_id,
                COUNT(*) AS clicks,
                SUM(charged_amount_minor_units) AS spend_minor_units
            FROM ads.ad_clicks
            WHERE validity = 'Valid'
            GROUP BY campaign_id
        ) stats ON stats.campaign_id = c.id
        WHERE c.store_id = @StoreId
        ORDER BY c.created_at DESC, c.id DESC;
        """;

    public async Task<IReadOnlyList<AuctionCandidateRecord>> GetActiveAuctionCandidatesAsync(
        string? query,
        Guid? categoryId,
        DateTimeOffset asOf,
        CancellationToken cancellationToken)
    {
        DateTimeOffset asOfUtc = asOf.ToUniversalTime();
        DateOnly budgetDate = DateOnly.FromDateTime(asOfUtc.UtcDateTime);
        string? queryNormalized = string.IsNullOrWhiteSpace(query)
            ? null
            : query.Trim().ToLowerInvariant();
        string? queryLikePattern = queryNormalized is null ? null : EscapeLikePattern(queryNormalized);
        string? categoryIdText = categoryId.HasValue && categoryId.Value != Guid.Empty
            ? categoryId.Value.ToString("D")
            : null;

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        IEnumerable<AuctionCandidateRow> rows = await connection.QueryAsync<AuctionCandidateRow>(
            new CommandDefinition(
                ActiveAuctionCandidatesSql,
                new
                {
                    BudgetDate = budgetDate,
                    AsOfUtc = asOfUtc,
                    CategoryIdText = categoryIdText,
                    QueryNormalized = queryNormalized,
                    QueryLikePattern = queryLikePattern,
                },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return [.. rows.Select(static row => row.ToRecord())];
    }

    public async Task<IReadOnlyList<PlacementBookingDto>> GetActivePlacementsAsync(
        string slotCode,
        DateTimeOffset asOf,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(slotCode))
        {
            return [];
        }

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        IEnumerable<PlacementBookingRow> rows = await connection.QueryAsync<PlacementBookingRow>(
            new CommandDefinition(
                ActivePlacementsSql,
                new
                {
                    SlotCode = slotCode.Trim(),
                    AsOfUtc = asOf.ToUniversalTime(),
                },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return [.. rows.Select(static row => row.ToDto())];
    }

    public async Task<IReadOnlyList<PlacementSlotDto>> GetPlacementSlotsAsync(
        bool activeOnly,
        CancellationToken cancellationToken)
    {
        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        IEnumerable<PlacementSlotRow> rows = await connection.QueryAsync<PlacementSlotRow>(
            new CommandDefinition(
                PlacementSlotsSql,
                new { ActiveOnly = activeOnly },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return [.. rows.Select(static row => row.ToDto())];
    }

    public async Task<IReadOnlyList<PlacementBookingDto>> GetPlacementCalendarAsync(
        Guid slotId,
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken cancellationToken)
    {
        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        IEnumerable<PlacementBookingRow> rows = await connection.QueryAsync<PlacementBookingRow>(
            new CommandDefinition(
                PlacementCalendarSql,
                new
                {
                    SlotId = slotId,
                    FromUtc = from.ToUniversalTime(),
                    ToUtc = to.ToUniversalTime(),
                },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return [.. rows.Select(static row => row.ToDto())];
    }

    public async Task<AdWalletDto?> GetWalletByStoreIdAsync(
        Guid storeId,
        CancellationToken cancellationToken)
    {
        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        AdWalletRow? row = await connection.QuerySingleOrDefaultAsync<AdWalletRow>(
            new CommandDefinition(
                WalletByStoreIdSql,
                new { StoreId = storeId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return row?.ToDto();
    }

    public async Task<IReadOnlyList<WalletEntryDto>> GetRecentWalletEntriesAsync(
        Guid walletId,
        int limit,
        CancellationToken cancellationToken)
    {
        int boundedLimit = Math.Clamp(limit, 1, 200);

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        IEnumerable<WalletEntryRow> rows = await connection.QueryAsync<WalletEntryRow>(
            new CommandDefinition(
                RecentWalletEntriesSql,
                new { WalletId = walletId, Limit = boundedLimit },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return [.. rows.Select(static row => row.ToDto())];
    }

    public async Task<CampaignDto?> GetCampaignByIdAsync(
        Guid campaignId,
        CancellationToken cancellationToken)
    {
        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        CampaignRow? row = await connection.QuerySingleOrDefaultAsync<CampaignRow>(
            new CommandDefinition(
                CampaignByIdSql,
                new { CampaignId = campaignId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return row?.ToDto();
    }

    public async Task<IReadOnlyList<CampaignPerformanceDto>> GetStoreCampaignsAsync(
        Guid storeId,
        CancellationToken cancellationToken)
    {
        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        IEnumerable<CampaignPerformanceRow> rows = await connection.QueryAsync<CampaignPerformanceRow>(
            new CommandDefinition(
                StoreCampaignsSql,
                new { StoreId = storeId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return [.. rows.Select(static row => row.ToDto())];
    }

    internal static string EscapeLikePattern(string value) =>
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);

    private static Guid[] ParseGuidArray(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<Guid[]>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private sealed class AuctionCandidateRow
    {
        public Guid CampaignId { get; init; }
        public Guid StoreId { get; init; }
        public long MaxCpcMinorUnits { get; init; }
        public string CurrencyCode { get; init; } = string.Empty;
        public string? TargetingProductIdsJson { get; init; }
        public decimal? QualityScore { get; init; }

        public AuctionCandidateRecord ToRecord() => new(
            CampaignId,
            StoreId,
            MaxCpcMinorUnits,
            CurrencyCode,
            ParseGuidArray(TargetingProductIdsJson),
            QualityScore);
    }

    private sealed class PlacementSlotRow
    {
        public Guid SlotId { get; init; }
        public string Code { get; init; } = string.Empty;
        public string NameEn { get; init; } = string.Empty;
        public string NameAr { get; init; } = string.Empty;
        public long DailyRateMinorUnits { get; init; }
        public string CurrencyCode { get; init; } = string.Empty;
        public int MinDurationDays { get; init; }
        public int MaxDurationDays { get; init; }
        public bool IsActive { get; init; }

        public PlacementSlotDto ToDto() => new(
            SlotId,
            Code,
            NameEn,
            NameAr,
            DailyRateMinorUnits,
            CurrencyCode,
            MinDurationDays,
            MaxDurationDays,
            IsActive);
    }

    private sealed class PlacementBookingRow
    {
        public Guid BookingId { get; init; }
        public Guid SlotId { get; init; }
        public Guid StoreId { get; init; }
        public DateTimeOffset StartsAt { get; init; }
        public DateTimeOffset EndsAt { get; init; }
        public long TotalFeeMinorUnits { get; init; }
        public string CurrencyCode { get; init; } = string.Empty;
        public string? CreativeUrl { get; init; }
        public string Status { get; init; } = string.Empty;

        public PlacementBookingDto ToDto() => new(
            BookingId,
            SlotId,
            StoreId,
            StartsAt,
            EndsAt,
            TotalFeeMinorUnits,
            CurrencyCode,
            CreativeUrl,
            Status);
    }

    private sealed class AdWalletRow
    {
        public Guid WalletId { get; init; }
        public Guid StoreId { get; init; }
        public long BalanceMinorUnits { get; init; }
        public long LowBalanceThresholdMinorUnits { get; init; }
        public string CurrencyCode { get; init; } = string.Empty;
        public DateTimeOffset UpdatedAt { get; init; }

        public AdWalletDto ToDto() => new(
            WalletId,
            StoreId,
            BalanceMinorUnits,
            LowBalanceThresholdMinorUnits,
            CurrencyCode,
            UpdatedAt);
    }

    private sealed class WalletEntryRow
    {
        public Guid EntryId { get; init; }
        public Guid WalletId { get; init; }
        public string Direction { get; init; } = string.Empty;
        public string Kind { get; init; } = string.Empty;
        public long AmountMinorUnits { get; init; }
        public long BalanceAfterMinorUnits { get; init; }
        public string CurrencyCode { get; init; } = string.Empty;
        public string Reference { get; init; } = string.Empty;
        public DateTimeOffset OccurredAt { get; init; }

        public WalletEntryDto ToDto() => new(
            EntryId,
            WalletId,
            Direction,
            Kind,
            AmountMinorUnits,
            BalanceAfterMinorUnits,
            CurrencyCode,
            Reference,
            OccurredAt);
    }

    private sealed class CampaignRow
    {
        public Guid CampaignId { get; init; }
        public Guid StoreId { get; init; }
        public string Name { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;
        public long MaxCpcMinorUnits { get; init; }
        public long DailyBudgetLimitMinorUnits { get; init; }
        public long DailyBudgetSpentMinorUnits { get; init; }
        public string CurrencyCode { get; init; } = string.Empty;
        public DateOnly BudgetDate { get; init; }
        public DateTimeOffset? ScheduleStartsAt { get; init; }
        public DateTimeOffset? ScheduleEndsAt { get; init; }

        public CampaignDto ToDto() => new(
            CampaignId,
            StoreId,
            Name,
            Status,
            MaxCpcMinorUnits,
            DailyBudgetLimitMinorUnits,
            DailyBudgetSpentMinorUnits,
            CurrencyCode,
            BudgetDate,
            ScheduleStartsAt,
            ScheduleEndsAt);
    }

    private sealed class CampaignPerformanceRow
    {
        public Guid CampaignId { get; init; }
        public Guid StoreId { get; init; }
        public string Name { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;
        public long MaxCpcMinorUnits { get; init; }
        public long DailyBudgetLimitMinorUnits { get; init; }
        public long DailyBudgetSpentMinorUnits { get; init; }
        public string CurrencyCode { get; init; } = string.Empty;
        public DateOnly BudgetDate { get; init; }
        public DateTimeOffset? ScheduleStartsAt { get; init; }
        public DateTimeOffset? ScheduleEndsAt { get; init; }
        public long Impressions { get; init; }
        public long Clicks { get; init; }
        public long SpendMinorUnits { get; init; }
        public long Conversions { get; init; }
        public long RevenueMinorUnits { get; init; }

        public CampaignPerformanceDto ToDto() => new(
            CampaignId,
            StoreId,
            Name,
            Status,
            MaxCpcMinorUnits,
            DailyBudgetLimitMinorUnits,
            DailyBudgetSpentMinorUnits,
            CurrencyCode,
            BudgetDate,
            ScheduleStartsAt,
            ScheduleEndsAt,
            Impressions,
            Clicks,
            SpendMinorUnits,
            Conversions,
            RevenueMinorUnits);
    }
}
