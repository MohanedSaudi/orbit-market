using Orbit.Modules.Catalog.Contracts.Dtos;

namespace Orbit.Modules.Catalog.Application.Products.GetListingDetails;

internal sealed record ListingVariantDetailsDto(
    Guid VariantId,
    string Sku,
    LocalizedTextDto Title,
    IReadOnlyDictionary<string, string> Attributes,
    long? DisplayPriceMinor,
    string Currency,
    int AvailableQuantity,
    bool InStock,
    bool IsActive);

internal sealed record ListingDetailsDto(
    Guid ListingId,
    Guid StoreId,
    string? StoreName,
    string? StoreNameAr,
    Guid CategoryId,
    LocalizedTextDto CategoryName,
    string CategorySlug,
    LocalizedTextDto Title,
    LocalizedTextDto? Description,
    string Slug,
    string? Brand,
    long? MinPriceMinor,
    string Currency,
    bool InStock,
    int TotalAvailableQuantity,
    decimal RatingAverage,
    int RatingCount,
    DateTimeOffset? PublishedAt,
    IReadOnlyDictionary<string, string> Attributes,
    IReadOnlyList<ListingVariantDetailsDto> Variants,
    IReadOnlyList<ProductMediaDto> Media);

internal sealed record GetListingDetailsResponse(ListingDetailsDto Listing);
