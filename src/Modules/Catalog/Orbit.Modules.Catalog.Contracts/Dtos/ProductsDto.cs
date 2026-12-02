namespace Orbit.Modules.Catalog.Contracts.Dtos;

public sealed record ProductMediaDto(
    Guid Id,
    string StorageKey,
    string ContentType,
    string? AltText,
    int DisplayOrder,
    bool IsPrimary);

public sealed record VariantSummaryDto(
    Guid VariantId,
    Guid ProductId,
    Guid StoreId,
    string Sku,
    LocalizedTextDto Title,
    IReadOnlyDictionary<string, string> Attributes,
    bool IsActive);

public sealed record ProductSummaryDto(
    Guid ProductId,
    Guid StoreId,
    Guid CategoryId,
    LocalizedTextDto Title,
    LocalizedTextDto? Description,
    string Slug,
    string? Brand,
    string Status,
    IReadOnlyDictionary<string, string> Attributes,
    IReadOnlyList<VariantSummaryDto> Variants,
    IReadOnlyList<ProductMediaDto> Media);

public sealed record ListingSummaryDto(
    Guid ProductId,
    Guid StoreId,
    string? StoreName,
    string? StoreNameAr,
    Guid CategoryId,
    LocalizedTextDto Title,
    string Slug,
    string? Brand,
    long? MinPriceMinor,
    string Currency,
    decimal RatingAverage,
    int RatingCount,
    string? PrimaryImageStorageKey,
    DateTimeOffset? PublishedAt);
