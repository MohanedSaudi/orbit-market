using System.Data.Common;
using System.Text.Json;

using Dapper;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Catalog.Application.Products.GetListingDetails;
using Orbit.Modules.Catalog.Contracts.Dtos;

namespace Orbit.Modules.Catalog.Infrastructure.Products;

internal sealed class DapperListingDetailsReadRepository(
    IDbConnectionFactory connectionFactory) : IListingDetailsReadRepository
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    private const string GetListingSql = """
        SELECT p.id AS ListingId,
               p.store_id AS StoreId,
               s.name AS StoreName,
               s.name_ar AS StoreNameAr,
               p.category_id AS CategoryId,
               c.name_ar AS CategoryNameAr,
               c.name_en AS CategoryNameEn,
               c.slug AS CategorySlug,
               p.title_ar AS TitleAr,
               p.title_en AS TitleEn,
               p.description_ar AS DescriptionAr,
               p.description_en AS DescriptionEn,
               p.slug AS Slug,
               p.brand AS Brand,
               p.min_price_minor AS MinPriceMinor,
               p.currency AS Currency,
               p.rating_average AS RatingAverage,
               p.rating_count AS RatingCount,
               p.published_at AS PublishedAt,
               p.attributes::text AS AttributesJson
        FROM "catalog".products p
        INNER JOIN "catalog".categories c ON c.id = p.category_id
        LEFT JOIN "catalog".store_summaries s ON s.id = p.store_id
        WHERE p.id = @ListingId
          AND p.status = 'Published'
          AND COALESCE(s.is_active, TRUE) = TRUE
        LIMIT 1;
        """;

    private const string GetVariantsSql = """
        SELECT v.id AS VariantId,
               v.sku AS Sku,
               v.title_ar AS TitleAr,
               v.title_en AS TitleEn,
               v.attributes::text AS AttributesJson,
               v.display_price_minor AS DisplayPriceMinor,
               v.currency AS Currency,
               v.available_quantity AS AvailableQuantity,
               v.is_active AS IsActive
        FROM "catalog".variants v
        WHERE v.product_id = @ListingId
        ORDER BY v.created_at ASC, v.id ASC;
        """;

    private const string GetMediaSql = """
        SELECT pm.id AS Id,
               pm.storage_key AS StorageKey,
               pm.content_type AS ContentType,
               pm.alt_text AS AltText,
               pm.display_order AS DisplayOrder,
               pm.is_primary AS IsPrimary
        FROM "catalog".product_media pm
        WHERE pm.product_id = @ListingId
        ORDER BY pm.is_primary DESC, pm.display_order ASC, pm.id ASC;
        """;

    public async Task<ListingDetailsDto?> GetByListingIdAsync(Guid listingId, CancellationToken cancellationToken)
    {
        if (listingId == Guid.Empty)
        {
            return null;
        }

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        ListingRow? row = await connection.QuerySingleOrDefaultAsync<ListingRow>(
            new CommandDefinition(
                commandText: GetListingSql,
                parameters: new { ListingId = listingId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        if (row is null)
        {
            return null;
        }

        IEnumerable<VariantRow> variantRows = await connection.QueryAsync<VariantRow>(
            new CommandDefinition(
                commandText: GetVariantsSql,
                parameters: new { ListingId = listingId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        IEnumerable<MediaRow> mediaRows = await connection.QueryAsync<MediaRow>(
            new CommandDefinition(
                commandText: GetMediaSql,
                parameters: new { ListingId = listingId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        IReadOnlyList<ListingVariantDetailsDto> variants =
        [
            .. variantRows.Select(static v => new ListingVariantDetailsDto(
                v.VariantId,
                v.Sku,
                new LocalizedTextDto(v.TitleAr, v.TitleEn),
                DeserializeDictionary(v.AttributesJson),
                v.DisplayPriceMinor,
                v.Currency,
                v.AvailableQuantity,
                v.IsActive && v.AvailableQuantity > 0,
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

        int totalAvailable = variants
            .Where(static v => v.IsActive)
            .Sum(static v => Math.Max(0, v.AvailableQuantity));

        bool inStock = totalAvailable > 0;

        LocalizedTextDto? description = row.DescriptionAr is not null || row.DescriptionEn is not null
            ? new LocalizedTextDto(row.DescriptionAr ?? string.Empty, row.DescriptionEn ?? string.Empty)
            : null;

        return new ListingDetailsDto(
            row.ListingId,
            row.StoreId,
            row.StoreName,
            row.StoreNameAr,
            row.CategoryId,
            new LocalizedTextDto(row.CategoryNameAr, row.CategoryNameEn),
            row.CategorySlug,
            new LocalizedTextDto(row.TitleAr, row.TitleEn),
            description,
            row.Slug,
            row.Brand,
            row.MinPriceMinor,
            row.Currency,
            inStock,
            totalAvailable,
            row.RatingAverage,
            row.RatingCount,
            row.PublishedAt,
            DeserializeDictionary(row.AttributesJson),
            variants,
            media);
    }

    private static Dictionary<string, string> DeserializeDictionary(string? json)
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

    private sealed class ListingRow
    {
        public Guid ListingId { get; init; }
        public Guid StoreId { get; init; }
        public string? StoreName { get; init; }
        public string? StoreNameAr { get; init; }
        public Guid CategoryId { get; init; }
        public string CategoryNameAr { get; init; } = string.Empty;
        public string CategoryNameEn { get; init; } = string.Empty;
        public string CategorySlug { get; init; } = string.Empty;
        public string TitleAr { get; init; } = string.Empty;
        public string TitleEn { get; init; } = string.Empty;
        public string? DescriptionAr { get; init; }
        public string? DescriptionEn { get; init; }
        public string Slug { get; init; } = string.Empty;
        public string? Brand { get; init; }
        public long? MinPriceMinor { get; init; }
        public string Currency { get; init; } = "EGP";
        public decimal RatingAverage { get; init; }
        public int RatingCount { get; init; }
        public DateTimeOffset? PublishedAt { get; init; }
        public string? AttributesJson { get; init; }
    }

    private sealed class VariantRow
    {
        public Guid VariantId { get; init; }
        public string Sku { get; init; } = string.Empty;
        public string TitleAr { get; init; } = string.Empty;
        public string TitleEn { get; init; } = string.Empty;
        public string? AttributesJson { get; init; }
        public long? DisplayPriceMinor { get; init; }
        public string Currency { get; init; } = "EGP";
        public int AvailableQuantity { get; init; }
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
}
