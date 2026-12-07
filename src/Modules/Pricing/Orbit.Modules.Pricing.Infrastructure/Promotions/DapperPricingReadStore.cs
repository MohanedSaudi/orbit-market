using System.Data.Common;
using System.Text.Json;

using Dapper;

using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Contracts.Dtos;

namespace Orbit.Modules.Pricing.Infrastructure.Promotions;

internal sealed class DapperPricingReadStore(IDbConnectionFactory connectionFactory) : IPricingReadStore
{
    private const string SelectPromotionColumns = """
        SELECT
            id AS PromotionId,
            store_id AS StoreId,
            campaign_id AS CampaignId,
            name AS Name,
            stage AS Stage,
            stacking_group AS StackingGroup,
            priority AS Priority,
            starts_at AS StartsAt,
            ends_at AS EndsAt,
            total_budget_minor_units AS TotalBudgetMinorUnits,
            spent_budget_minor_units AS SpentBudgetMinorUnits,
            budget_currency AS BudgetCurrencyCode,
            allows_coupon_stacking AS AllowsCouponStacking,
            is_active AS IsActive,
            expired_at AS ExpiredAt,
            rule_discount_kind AS RuleDiscountKind,
            rule_percentage AS RulePercentage,
            rule_amount_minor_units AS RuleAmountMinorUnits,
            rule_max_discount_minor_units AS RuleMaxDiscountMinorUnits,
            rule_minimum_basket_minor_units AS RuleMinimumBasketMinorUnits,
            rule_buy_quantity AS RuleBuyQuantity,
            rule_get_quantity AS RuleGetQuantity,
            rule_currency AS RuleCurrencyCode,
            rule_funding AS RuleFunding,
            rule_target_sku_ids::text AS RuleTargetSkuIdsJson,
            created_at AS CreatedAt,
            updated_at AS UpdatedAt
        FROM pricing.promotions
        """;

    private const string SelectCouponColumns = """
        SELECT
            id AS CouponId,
            store_id AS StoreId,
            code AS Code,
            discount_kind AS DiscountKind,
            percentage AS Percentage,
            fixed_amount_minor_units AS FixedAmountMinorUnits,
            max_discount_minor_units AS MaxDiscountMinorUnits,
            minimum_basket_minor_units AS MinimumBasketMinorUnits,
            COALESCE(fixed_amount_currency, max_discount_currency, minimum_basket_currency, 'EGP') AS CurrencyCode,
            global_cap AS GlobalCap,
            per_user_limit AS PerUserLimit,
            used_count AS UsedCount,
            starts_at AS StartsAt,
            ends_at AS EndsAt,
            is_stackable AS IsStackable,
            allow_flash_sale_items AS AllowFlashSaleItems,
            is_active AS IsActive,
            created_at AS CreatedAt,
            updated_at AS UpdatedAt
        FROM pricing.coupons
        """;

    public async Task<PromotionDto?> GetPromotionByIdAsync(Guid promotionId, CancellationToken cancellationToken)
    {
        await using DbConnection connection = await connectionFactory.OpenReadConnectionAsync(cancellationToken).ConfigureAwait(false);
        PromotionRow? row = await connection.QuerySingleOrDefaultAsync<PromotionRow>(
            new CommandDefinition(
                $"{SelectPromotionColumns} WHERE id = @PromotionId;",
                new { PromotionId = promotionId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return row is null ? null : MapPromotion(row);
    }

    public async Task<IReadOnlyList<PromotionDto>> ListPromotionsAsync(
        Guid? storeId,
        bool activeOnly,
        DateTimeOffset asOfUtc,
        int limit,
        CancellationToken cancellationToken)
    {
        const string sql = $"{SelectPromotionColumns} " + """
            WHERE (@StoreId IS NULL OR store_id = @StoreId)
              AND (NOT @ActiveOnly OR (is_active = TRUE AND starts_at <= @AsOfUtc AND ends_at > @AsOfUtc))
            ORDER BY priority ASC, created_at DESC
            LIMIT @Limit;
            """;

        await using DbConnection connection = await connectionFactory.OpenReadConnectionAsync(cancellationToken).ConfigureAwait(false);
        IEnumerable<PromotionRow> rows = await connection.QueryAsync<PromotionRow>(
            new CommandDefinition(
                sql,
                new { StoreId = storeId, ActiveOnly = activeOnly, AsOfUtc = asOfUtc.ToUniversalTime(), Limit = limit },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return [.. rows.Select(MapPromotion)];
    }

    public async Task<IReadOnlyList<PlatformCampaignDto>> ListPlatformCampaignsAsync(
        bool activeOnly,
        int limit,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT
                id AS CampaignId,
                name AS Name,
                description AS Description,
                starts_at AS StartsAt,
                ends_at AS EndsAt,
                is_active AS IsActive,
                funding AS Funding,
                created_at AS CreatedAt,
                updated_at AS UpdatedAt
            FROM pricing.platform_campaigns
            WHERE (NOT @ActiveOnly OR is_active = TRUE)
            ORDER BY starts_at DESC, created_at DESC
            LIMIT @Limit;
            """;

        await using DbConnection connection = await connectionFactory.OpenReadConnectionAsync(cancellationToken).ConfigureAwait(false);
        IEnumerable<PlatformCampaignDto> rows = await connection.QueryAsync<PlatformCampaignDto>(
            new CommandDefinition(
                sql,
                new { ActiveOnly = activeOnly, Limit = limit },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return [.. rows];
    }

    public async Task<CouponDto?> GetCouponByIdAsync(Guid couponId, CancellationToken cancellationToken)
    {
        await using DbConnection connection = await connectionFactory.OpenReadConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await connection.QuerySingleOrDefaultAsync<CouponDto>(
            new CommandDefinition(
                $"{SelectCouponColumns} WHERE id = @CouponId;",
                new { CouponId = couponId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<CouponDto>> ListCouponsAsync(
        Guid? storeId,
        bool activeOnly,
        int limit,
        CancellationToken cancellationToken)
    {
        const string sql = $"{SelectCouponColumns} " + """
            WHERE (@StoreId IS NULL OR store_id = @StoreId)
              AND (NOT @ActiveOnly OR is_active = TRUE)
            ORDER BY created_at DESC, id DESC
            LIMIT @Limit;
            """;

        await using DbConnection connection = await connectionFactory.OpenReadConnectionAsync(cancellationToken).ConfigureAwait(false);
        IEnumerable<CouponDto> rows = await connection.QueryAsync<CouponDto>(
            new CommandDefinition(
                sql,
                new { StoreId = storeId, ActiveOnly = activeOnly, Limit = limit },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return [.. rows];
    }

    private static PromotionDto MapPromotion(PromotionRow row)
    {
        IReadOnlyList<Guid> targetSkuIds = string.IsNullOrWhiteSpace(row.RuleTargetSkuIdsJson)
            ? []
            : JsonSerializer.Deserialize<Guid[]>(row.RuleTargetSkuIdsJson) ?? [];

        return new PromotionDto(
            row.PromotionId,
            row.StoreId,
            row.CampaignId,
            row.Name,
            row.Stage,
            row.StackingGroup,
            row.Priority,
            row.StartsAt,
            row.EndsAt,
            row.TotalBudgetMinorUnits,
            row.SpentBudgetMinorUnits,
            row.BudgetCurrencyCode,
            row.AllowsCouponStacking,
            row.IsActive,
            row.ExpiredAt,
            new PromotionRuleDto(
                row.RuleDiscountKind,
                row.RulePercentage,
                row.RuleAmountMinorUnits,
                row.RuleMaxDiscountMinorUnits,
                row.RuleMinimumBasketMinorUnits,
                row.RuleBuyQuantity,
                row.RuleGetQuantity,
                row.RuleCurrencyCode ?? Currency.Egp.Code,
                row.RuleFunding,
                targetSkuIds),
            row.CreatedAt,
            row.UpdatedAt);
    }

    private sealed class PromotionRow
    {
        public Guid PromotionId { get; init; }
        public Guid StoreId { get; init; }
        public Guid? CampaignId { get; init; }
        public string Name { get; init; } = string.Empty;
        public string Stage { get; init; } = string.Empty;
        public string StackingGroup { get; init; } = string.Empty;
        public int Priority { get; init; }
        public DateTimeOffset StartsAt { get; init; }
        public DateTimeOffset EndsAt { get; init; }
        public long? TotalBudgetMinorUnits { get; init; }
        public long SpentBudgetMinorUnits { get; init; }
        public string BudgetCurrencyCode { get; init; } = string.Empty;
        public bool AllowsCouponStacking { get; init; }
        public bool IsActive { get; init; }
        public DateTimeOffset? ExpiredAt { get; init; }
        public string RuleDiscountKind { get; init; } = string.Empty;
        public decimal RulePercentage { get; init; }
        public long? RuleAmountMinorUnits { get; init; }
        public long? RuleMaxDiscountMinorUnits { get; init; }
        public long? RuleMinimumBasketMinorUnits { get; init; }
        public int? RuleBuyQuantity { get; init; }
        public int? RuleGetQuantity { get; init; }
        public string? RuleCurrencyCode { get; init; }
        public string RuleFunding { get; init; } = string.Empty;
        public string? RuleTargetSkuIdsJson { get; init; }
        public DateTimeOffset CreatedAt { get; init; }
        public DateTimeOffset UpdatedAt { get; init; }
    }
}
