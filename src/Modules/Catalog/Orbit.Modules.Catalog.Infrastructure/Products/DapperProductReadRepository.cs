using System.Data.Common;
using System.Text.Json;

using Dapper;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Catalog.Application.Abstractions;
using Orbit.Modules.Catalog.Contracts.Dtos;

namespace Orbit.Modules.Catalog.Infrastructure.Products;

internal sealed class DapperProductReadRepository(
    IDbConnectionFactory connectionFactory) : IProductReadRepository
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    private const string GetByIdSql = """
        SELECT id AS ProductId,
               store_id AS StoreId,
               category_id AS CategoryId,
               title_ar AS TitleAr,
               title_en AS TitleEn,
               description_ar AS DescriptionAr,
               description_en AS DescriptionEn,
               slug AS Slug,
               brand AS Brand,
               status AS Status,
               attributes::text AS AttributesJson
        FROM "catalog".products
        WHERE id = @ProductId
        LIMIT 1;
        """;

    private const string GetVariantsByProductIdSql = """
        SELECT id AS VariantId,
               product_id AS ProductId,
               sku AS Sku,
               title_ar AS TitleAr,
               title_en AS TitleEn,
               attributes::text AS AttributesJson,
               is_active AS IsActive
        FROM "catalog".variants
        WHERE product_id = @ProductId
        ORDER BY created_at ASC, id ASC;
        """;

    private const string GetMediaByProductIdSql = """
        SELECT id AS Id,
               storage_key AS StorageKey,
               content_type AS ContentType,
               alt_text AS AltText,
               display_order AS DisplayOrder,
               is_primary AS IsPrimary
        FROM "catalog".product_media
        WHERE product_id = @ProductId
        ORDER BY display_order ASC, id ASC;
        """;

    private const string ListByStoreSql = """
        SELECT p.id AS ProductId,
               p.store_id AS StoreId,
               p.category_id AS CategoryId,
               p.title_ar AS TitleAr,
               p.title_en AS TitleEn,
               p.slug AS Slug,
               p.brand AS Brand,
               p.status AS Status,
               (SELECT COUNT(*)::int FROM "catalog".variants v WHERE v.product_id = p.id) AS VariantCount,
               p.created_at AS CreatedAt,
               p.updated_at AS UpdatedAt
        FROM "catalog".products p
        WHERE p.store_id = @StoreId
          AND (@Status IS NULL OR p.status = @Status)
          AND (@CursorCreatedAt IS NULL
               OR p.created_at < @CursorCreatedAt
               OR (p.created_at = @CursorCreatedAt AND p.id < @CursorId))
        ORDER BY p.created_at DESC, p.id DESC
        LIMIT @Limit;
        """;

    public async Task<ProductSummaryDto?> GetByIdAsync(Guid productId, CancellationToken cancellationToken)
    {
        if (productId == Guid.Empty)
        {
            return null;
        }

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        ProductRow? row = await connection.QuerySingleOrDefaultAsync<ProductRow>(
            new CommandDefinition(
                commandText: GetByIdSql,
                parameters: new { ProductId = productId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        if (row is null)
        {
            return null;
        }

        IEnumerable<VariantRow> variantRows = await connection.QueryAsync<VariantRow>(
            new CommandDefinition(
                commandText: GetVariantsByProductIdSql,
                parameters: new { ProductId = productId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        IEnumerable<MediaRow> mediaRows = await connection.QueryAsync<MediaRow>(
            new CommandDefinition(
                commandText: GetMediaByProductIdSql,
                parameters: new { ProductId = productId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        LocalizedTextDto? description = row.DescriptionAr is not null || row.DescriptionEn is not null
            ? new LocalizedTextDto(row.DescriptionAr ?? string.Empty, row.DescriptionEn ?? string.Empty)
            : null;

        IReadOnlyList<VariantSummaryDto> variants =
        [
            .. variantRows.Select(v => new VariantSummaryDto(
                v.VariantId,
                v.ProductId,
                row.StoreId,
                v.Sku,
                new LocalizedTextDto(v.TitleAr, v.TitleEn),
                DeserializeDictionary(v.AttributesJson),
                v.IsActive)),
        ];

        IReadOnlyList<ProductMediaDto> media =
        [
            .. mediaRows.Select(static m => new ProductMediaDto(
                m.Id,
                m.StorageKey,
                m.ContentType,
                m.AltText,
                m.DisplayOrder,
                m.IsPrimary)),
        ];

        return new ProductSummaryDto(
            row.ProductId,
            row.StoreId,
            row.CategoryId,
            new LocalizedTextDto(row.TitleAr, row.TitleEn),
            description,
            row.Slug,
            row.Brand,
            row.Status,
            DeserializeDictionary(row.AttributesJson),
            variants,
            media);
    }

    public async Task<IReadOnlyList<VendorProductListItem>> ListByStoreAsync(
        Guid storeId,
        string? status,
        int limit,
        DateTimeOffset? cursorCreatedAt,
        Guid? cursorId,
        CancellationToken cancellationToken)
    {
        if (storeId == Guid.Empty)
        {
            return [];
        }

        int clampedLimit = Math.Clamp(limit, 1, 201);

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        IEnumerable<VendorProductRow> rows = await connection.QueryAsync<VendorProductRow>(
            new CommandDefinition(
                commandText: ListByStoreSql,
                parameters: new
                {
                    StoreId = storeId,
                    Status = string.IsNullOrWhiteSpace(status) ? null : status.Trim(),
                    Limit = clampedLimit,
                    CursorCreatedAt = cursorCreatedAt?.ToUniversalTime(),
                    CursorId = cursorId ?? Guid.Empty
                },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return
        [
            .. rows.Select(static r => new VendorProductListItem(
                r.ProductId,
                r.StoreId,
                r.CategoryId,
                new LocalizedTextDto(r.TitleAr, r.TitleEn),
                r.Slug,
                r.Brand,
                r.Status,
                r.VariantCount,
                r.CreatedAt,
                r.UpdatedAt)),
        ];
    }

    internal static Dictionary<string, string> DeserializeDictionary(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        Dictionary<string, string>? parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(json, SerializerOptions);
        return parsed is null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : new Dictionary<string, string>(parsed, StringComparer.Ordinal);
    }

    private sealed class ProductRow
    {
        public Guid ProductId { get; init; }

        public Guid StoreId { get; init; }

        public Guid CategoryId { get; init; }

        public string TitleAr { get; init; } = string.Empty;

        public string TitleEn { get; init; } = string.Empty;

        public string? DescriptionAr { get; init; }

        public string? DescriptionEn { get; init; }

        public string Slug { get; init; } = string.Empty;

        public string? Brand { get; init; }

        public string Status { get; init; } = string.Empty;

        public string? AttributesJson { get; init; }
    }

    private sealed class VariantRow
    {
        public Guid VariantId { get; init; }

        public Guid ProductId { get; init; }

        public string Sku { get; init; } = string.Empty;

        public string TitleAr { get; init; } = string.Empty;

        public string TitleEn { get; init; } = string.Empty;

        public string? AttributesJson { get; init; }

        public bool IsActive { get; init; }
    }

    private sealed class MediaRow
    {
        public Guid Id { get; init; }

        public string StorageKey { get; init; } = string.Empty;

        public string ContentType { get; init; } = string.Empty;

        public string? AltText { get; init; }

        public int DisplayOrder { get; init; }

        public bool IsPrimary { get; init; }
    }

    private sealed class VendorProductRow
    {
        public Guid ProductId { get; init; }

        public Guid StoreId { get; init; }

        public Guid CategoryId { get; init; }

        public string TitleAr { get; init; } = string.Empty;

        public string TitleEn { get; init; } = string.Empty;

        public string Slug { get; init; } = string.Empty;

        public string? Brand { get; init; }

        public string Status { get; init; } = string.Empty;

        public int VariantCount { get; init; }

        public DateTimeOffset CreatedAt { get; init; }

        public DateTimeOffset UpdatedAt { get; init; }
    }
}
