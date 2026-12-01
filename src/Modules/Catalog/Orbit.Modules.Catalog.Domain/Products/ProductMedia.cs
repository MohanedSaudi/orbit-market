using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Catalog.Domain.Products;

internal sealed class ProductMedia : Entity<ProductMediaId>
{
    public const int MaxStorageKeyLength = 500;
    public const int MaxContentTypeLength = 128;
    public const int MaxAltTextLength = 250;

    private ProductMedia()
    {
        ProductId = null!;
        StorageKey = string.Empty;
        ContentType = string.Empty;
    }

    private ProductMedia(
        ProductMediaId id,
        ProductId productId,
        string storageKey,
        string contentType,
        string? altText,
        int displayOrder,
        bool isPrimary,
        DateTimeOffset uploadedAt)
        : base(id)
    {
        ProductId = productId;
        StorageKey = storageKey;
        ContentType = contentType;
        AltText = altText;
        DisplayOrder = displayOrder;
        IsPrimary = isPrimary;
        UploadedAt = uploadedAt;
    }

    public ProductId ProductId { get; private set; }

    public string StorageKey { get; private set; }

    public string ContentType { get; private set; }

    public string? AltText { get; private set; }

    public int DisplayOrder { get; private set; }

    public bool IsPrimary { get; private set; }

    public DateTimeOffset UploadedAt { get; private set; }

    public static Result<ProductMedia> Create(
        ProductId productId,
        string? storageKey,
        string? contentType,
        int displayOrder,
        bool isPrimary,
        TimeProvider timeProvider,
        string? altText = null)
    {
        ArgumentNullException.ThrowIfNull(productId);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (string.IsNullOrWhiteSpace(storageKey) || storageKey.Trim().Length > MaxStorageKeyLength)
        {
            return ProductErrors.InvalidMediaStorageKey;
        }

        if (string.IsNullOrWhiteSpace(contentType) || contentType.Trim().Length > MaxContentTypeLength)
        {
            return ProductErrors.InvalidMediaContentType;
        }

        if (displayOrder < 0)
        {
            return ProductErrors.InvalidMediaDisplayOrder;
        }

        string? trimmedAltText = string.IsNullOrWhiteSpace(altText) ? null : altText.Trim();
        if (trimmedAltText is not null && trimmedAltText.Length > MaxAltTextLength)
        {
            return ProductErrors.MediaAltTextTooLong;
        }

        return Result.Success(new ProductMedia(
            ProductMediaId.New(timeProvider),
            productId,
            storageKey.Trim(),
            contentType.Trim().ToLowerInvariant(),
            trimmedAltText,
            displayOrder,
            isPrimary,
            timeProvider.GetUtcNow()));
    }

    internal void SetPrimary(bool isPrimary) => IsPrimary = isPrimary;
}
