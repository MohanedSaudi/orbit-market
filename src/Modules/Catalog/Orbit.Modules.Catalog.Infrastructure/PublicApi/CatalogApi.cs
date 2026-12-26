using System.Data.Common;

using Dapper;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Catalog.Application.Abstractions;
using Orbit.Modules.Catalog.Contracts;
using Orbit.Modules.Catalog.Contracts.Dtos;
using Orbit.Modules.Catalog.Infrastructure.Categories;
using Orbit.Modules.Catalog.Infrastructure.Products;

namespace Orbit.Modules.Catalog.Infrastructure.PublicApi;

internal sealed class CatalogApi(
    IDbConnectionFactory connectionFactory,
    IProductReadRepository productReadRepository) : ICatalogApi
{
    private const string GetVariantByIdSql = """
        SELECT v.id AS VariantId,
               v.product_id AS ProductId,
               p.store_id AS StoreId,
               v.sku AS Sku,
               v.title_ar AS TitleAr,
               v.title_en AS TitleEn,
               v.attributes::text AS AttributesJson,
               v.is_active AS IsActive
        FROM "catalog".variants v
        INNER JOIN "catalog".products p ON p.id = v.product_id
        WHERE v.id = @VariantId
        LIMIT 1;
        """;

    private const string GetVariantsByIdsSql = """
        SELECT v.id AS VariantId,
               v.product_id AS ProductId,
               p.store_id AS StoreId,
               v.sku AS Sku,
               v.title_ar AS TitleAr,
               v.title_en AS TitleEn,
               v.attributes::text AS AttributesJson,
               v.is_active AS IsActive
        FROM "catalog".variants v
        INNER JOIN "catalog".products p ON p.id = v.product_id
        WHERE v.id = ANY(@VariantIds)
        ORDER BY v.created_at ASC, v.id ASC;
        """;

    private const string GetCategoryByIdSql = """
        SELECT id AS Id,
               name_ar AS NameAr,
               name_en AS NameEn,
               slug AS Slug,
               parent_id AS ParentId,
               is_active AS IsActive,
               attribute_template::text AS AttributeTemplateJson
        FROM "catalog".categories
        WHERE id = @CategoryId
        LIMIT 1;
        """;

    public Task<ProductSummaryDto?> GetProductAsync(Guid productId, CancellationToken cancellationToken)
        => productReadRepository.GetByIdAsync(productId, cancellationToken);

    public async Task<VariantSummaryDto?> GetVariantAsync(Guid variantId, CancellationToken cancellationToken)
    {
        if (variantId == Guid.Empty)
        {
            return null;
        }

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        VariantWithStoreRow? row = await connection.QuerySingleOrDefaultAsync<VariantWithStoreRow>(
            new CommandDefinition(
                commandText: GetVariantByIdSql,
                parameters: new { VariantId = variantId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return row is null ? null : MapVariant(row);
    }

    public async Task<IReadOnlyList<VariantSummaryDto>> GetVariantsByIdsAsync(
        IReadOnlyCollection<Guid> variantIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(variantIds);

        Guid[] ids = [.. variantIds.Where(static id => id != Guid.Empty).Distinct()];
        if (ids.Length == 0)
        {
            return [];
        }

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        IEnumerable<VariantWithStoreRow> rows = await connection.QueryAsync<VariantWithStoreRow>(
            new CommandDefinition(
                commandText: GetVariantsByIdsSql,
                parameters: new { VariantIds = ids },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return [.. rows.Select(MapVariant)];
    }

    public async Task<CategoryDto?> GetCategoryAsync(Guid categoryId, CancellationToken cancellationToken)
    {
        if (categoryId == Guid.Empty)
        {
            return null;
        }

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        DapperCategoryReadRepository.CategoryRow? row = await connection.QuerySingleOrDefaultAsync<DapperCategoryReadRepository.CategoryRow>(
            new CommandDefinition(
                commandText: GetCategoryByIdSql,
                parameters: new { CategoryId = categoryId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return row is null ? null : DapperCategoryReadRepository.MapDto(row);
    }

    private static VariantSummaryDto MapVariant(VariantWithStoreRow row) => new(
        row.VariantId,
        row.ProductId,
        row.StoreId,
        row.Sku,
        new LocalizedTextDto(row.TitleAr, row.TitleEn),
        DapperProductReadRepository.DeserializeDictionary(row.AttributesJson),
        row.IsActive);

    private sealed class VariantWithStoreRow
    {
        public Guid VariantId { get; init; }

        public Guid ProductId { get; init; }

        public Guid StoreId { get; init; }

        public string Sku { get; init; } = string.Empty;

        public string TitleAr { get; init; } = string.Empty;

        public string TitleEn { get; init; } = string.Empty;

        public string? AttributesJson { get; init; }

        public bool IsActive { get; init; }
    }
}
