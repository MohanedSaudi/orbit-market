using System.Data.Common;

using Dapper;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Contracts.Dtos;

namespace Orbit.Modules.Inventory.Infrastructure.FlashSales;

internal sealed class DapperFlashSaleReadRepository(
    IDbConnectionFactory connectionFactory) : IFlashSaleReadRepository
{
    private const string GetActiveRuleSql = """
        SELECT id AS FlashSaleRuleId,
               store_id AS StoreId,
               stock_item_id AS StockItemId,
               sku_id AS SkuId,
               max_per_buyer AS MaxPerBuyer,
               total_allocated AS TotalAllocated,
               bucket_count AS BucketCount,
               starts_at AS StartsAt,
               ends_at AS EndsAt,
               is_active AS IsActive
        FROM inventory.flash_sale_rules
        WHERE sku_id = @SkuId
          AND is_active = TRUE
          AND starts_at <= @UtcNow
          AND ends_at > @UtcNow
        ORDER BY created_at DESC, id DESC
        LIMIT 1;
        """;

    private const string GetBucketsSql = """
        SELECT id AS BucketId,
               bucket_index AS BucketIndex,
               allocated AS Allocated,
               reserved AS Reserved,
               committed AS Committed,
               (allocated - reserved - committed) AS Available
        FROM inventory.flash_sale_buckets
        WHERE flash_sale_rule_id = @FlashSaleRuleId
        ORDER BY bucket_index ASC;
        """;

    public async Task<FlashSaleRuleDto?> GetActiveBySkuIdAsync(
        Guid skuId,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken)
    {
        if (skuId == Guid.Empty)
        {
            return null;
        }

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        RuleRow? rule = await connection.QuerySingleOrDefaultAsync<RuleRow>(
            new CommandDefinition(
                commandText: GetActiveRuleSql,
                parameters: new { SkuId = skuId, UtcNow = utcNow.ToUniversalTime() },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        if (rule is null)
        {
            return null;
        }

        IEnumerable<FlashSaleBucketDto> buckets = await connection.QueryAsync<FlashSaleBucketDto>(
            new CommandDefinition(
                commandText: GetBucketsSql,
                parameters: new { rule.FlashSaleRuleId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return new FlashSaleRuleDto(
            rule.FlashSaleRuleId,
            rule.StoreId,
            rule.StockItemId,
            rule.SkuId,
            rule.MaxPerBuyer,
            rule.TotalAllocated,
            rule.BucketCount,
            rule.StartsAt,
            rule.EndsAt,
            rule.IsActive,
            [.. buckets]);
    }

    private sealed class RuleRow
    {
        public Guid FlashSaleRuleId { get; init; }

        public Guid StoreId { get; init; }

        public Guid StockItemId { get; init; }

        public Guid SkuId { get; init; }

        public int MaxPerBuyer { get; init; }

        public int TotalAllocated { get; init; }

        public int BucketCount { get; init; }

        public DateTimeOffset StartsAt { get; init; }

        public DateTimeOffset EndsAt { get; init; }

        public bool IsActive { get; init; }
    }
}
