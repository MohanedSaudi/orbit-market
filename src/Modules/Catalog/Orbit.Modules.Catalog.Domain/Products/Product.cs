using System.Text.RegularExpressions;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Domain.Categories;
using Orbit.Modules.Catalog.Domain.Products.Events;

namespace Orbit.Modules.Catalog.Domain.Products;

/// <summary>
/// Catalog product aggregate managing bilingual titles, category template attribute validation,
/// variants with unique SKUs, media items, and Draft -> Submitted -> Published/Rejected/Unpublished lifecycle.
/// </summary>
internal sealed partial class Product : AggregateRoot<ProductId>
{
    public const int MaxSlugLength = 160;
    public const int MaxBrandLength = 120;
    public const int MaxReasonLength = 500;

    private readonly List<Variant> _variants = [];
    private readonly List<ProductMedia> _media = [];
    private Dictionary<string, string> _attributes = new(StringComparer.Ordinal);

    private Product()
    {
        CategoryId = null!;
        Title = LocalizedText.Empty;
        Slug = string.Empty;
    }

    private Product(
        ProductId id,
        Guid storeId,
        CategoryId categoryId,
        LocalizedText title,
        LocalizedText? description,
        string slug,
        string? brand,
        Dictionary<string, string> attributes,
        DateTimeOffset createdAt)
        : base(id)
    {
        StoreId = storeId;
        CategoryId = categoryId;
        Title = title;
        Description = description;
        Slug = slug;
        Brand = brand;
        _attributes = attributes;
        Status = ProductStatus.Draft;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    public Guid StoreId { get; private set; }

    public CategoryId CategoryId { get; private set; }

    public LocalizedText Title { get; private set; }

    public LocalizedText? Description { get; private set; }

    public string Slug { get; private set; }

    public string? Brand { get; private set; }

    public ProductStatus Status { get; private set; }

    public IReadOnlyDictionary<string, string> Attributes => _attributes;

    public IReadOnlyCollection<Variant> Variants => _variants.AsReadOnly();

    public IReadOnlyCollection<ProductMedia> Media => _media.AsReadOnly();

    public DateTimeOffset? SubmittedAt { get; private set; }

    public DateTimeOffset? PublishedAt { get; private set; }

    public DateTimeOffset? RejectedAt { get; private set; }

    public DateTimeOffset? UnpublishedAt { get; private set; }

    public Guid? ReviewedByUserId { get; private set; }

    public string? RejectionReason { get; private set; }

    public string? UnpublishReason { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Result<Product> CreateDraft(
        Guid storeId,
        CategoryId? categoryId,
        LocalizedText? title,
        string? slug,
        TimeProvider timeProvider,
        LocalizedText? description = null,
        string? brand = null,
        IReadOnlyDictionary<string, string>? attributes = null)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (storeId == Guid.Empty)
        {
            return ProductErrors.StoreRequired;
        }

        if (categoryId is null)
        {
            return ProductErrors.CategoryRequired;
        }

        if (title is null)
        {
            return ProductErrors.TitleRequired;
        }

        Result<string> slugResult = NormalizeSlug(slug);
        if (slugResult.IsFailure)
        {
            return Result.Failure<Product>(slugResult.Error);
        }

        Result<string?> brandResult = NormalizeBrand(brand);
        if (brandResult.IsFailure)
        {
            return Result.Failure<Product>(brandResult.Error);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        return Result.Success(new Product(
            ProductId.New(timeProvider),
            storeId,
            categoryId,
            title,
            description,
            slugResult.Value,
            brandResult.Value,
            Variant.NormalizeAttributes(attributes),
            now));
    }

    public Result UpdateDetails(
        CategoryId? categoryId,
        LocalizedText? title,
        string? slug,
        LocalizedText? description,
        string? brand,
        IReadOnlyDictionary<string, string>? attributes,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status == ProductStatus.Submitted)
        {
            return ProductErrors.InvalidStateTransition;
        }

        if (categoryId is null)
        {
            return ProductErrors.CategoryRequired;
        }

        if (title is null)
        {
            return ProductErrors.TitleRequired;
        }

        if (Status == ProductStatus.Published && !title.IsComplete)
        {
            return ProductErrors.CompleteTitleRequired;
        }

        Result<string> slugResult = NormalizeSlug(slug);
        if (slugResult.IsFailure)
        {
            return slugResult;
        }

        Result<string?> brandResult = NormalizeBrand(brand);
        if (brandResult.IsFailure)
        {
            return brandResult;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        CategoryId = categoryId;
        Title = title;
        Description = description;
        Slug = slugResult.Value;
        Brand = brandResult.Value;
        _attributes = Variant.NormalizeAttributes(attributes);
        UpdatedAt = now;

        if (Status == ProductStatus.Published)
        {
            RaiseDomainEvent(new ProductChangedDomainEvent(
                StronglyTypedId.NewGuid(timeProvider),
                now,
                Id,
                StoreId,
                CategoryId,
                Title,
                Slug));
        }

        return Result.Success();
    }

    public Result<Variant> AddVariant(
        string? sku,
        LocalizedText? title,
        IReadOnlyDictionary<string, string>? attributes,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status == ProductStatus.Submitted)
        {
            return ProductErrors.InvalidStateTransition;
        }

        Result<Variant> variantResult = Variant.Create(Id, sku, title, attributes, timeProvider);
        if (variantResult.IsFailure)
        {
            return variantResult;
        }

        Variant variant = variantResult.Value;
        if (_variants.Any(existing => string.Equals(existing.Sku, variant.Sku, StringComparison.OrdinalIgnoreCase)))
        {
            return ProductErrors.DuplicateVariantSku(variant.Sku);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        _variants.Add(variant);
        UpdatedAt = now;

        if (Status == ProductStatus.Published)
        {
            RaiseProductChanged(now, timeProvider);
        }

        return Result.Success(variant);
    }

    public Result UpdateVariant(
        VariantId variantId,
        string? sku,
        LocalizedText? title,
        IReadOnlyDictionary<string, string>? attributes,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(variantId);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status == ProductStatus.Submitted)
        {
            return ProductErrors.InvalidStateTransition;
        }

        Variant? variant = _variants.FirstOrDefault(v => v.Id == variantId);
        if (variant is null)
        {
            return ProductErrors.VariantNotFound;
        }

        Result<string> skuResult = Variant.NormalizeSku(sku);
        if (skuResult.IsFailure)
        {
            return skuResult;
        }

        if (_variants.Any(existing =>
                existing.Id != variantId &&
                string.Equals(existing.Sku, skuResult.Value, StringComparison.OrdinalIgnoreCase)))
        {
            return ProductErrors.DuplicateVariantSku(skuResult.Value);
        }

        Result updateResult = variant.Update(skuResult.Value, title, attributes, timeProvider);
        if (updateResult.IsFailure)
        {
            return updateResult;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        UpdatedAt = now;

        if (Status == ProductStatus.Published)
        {
            RaiseProductChanged(now, timeProvider);
        }

        return Result.Success();
    }

    public Result RemoveVariant(VariantId variantId, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(variantId);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status == ProductStatus.Submitted)
        {
            return ProductErrors.InvalidStateTransition;
        }

        Variant? variant = _variants.FirstOrDefault(v => v.Id == variantId);
        if (variant is null)
        {
            return ProductErrors.VariantNotFound;
        }

        if (Status == ProductStatus.Published &&
            !_variants.Any(v => v.IsActive && v.Id != variantId))
        {
            return ProductErrors.ActiveVariantRequired;
        }

        _variants.Remove(variant);
        DateTimeOffset now = timeProvider.GetUtcNow();
        UpdatedAt = now;

        if (Status == ProductStatus.Published)
        {
            RaiseProductChanged(now, timeProvider);
        }

        return Result.Success();
    }

    public Result<ProductMedia> AddMedia(
        string? storageKey,
        string? contentType,
        int displayOrder,
        bool isPrimary,
        TimeProvider timeProvider,
        string? altText = null)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status == ProductStatus.Submitted)
        {
            return ProductErrors.InvalidStateTransition;
        }

        Result<ProductMedia> mediaResult = ProductMedia.Create(
            Id,
            storageKey,
            contentType,
            displayOrder,
            isPrimary,
            timeProvider,
            altText);

        if (mediaResult.IsFailure)
        {
            return mediaResult;
        }

        if (isPrimary)
        {
            foreach (ProductMedia existing in _media)
            {
                existing.SetPrimary(false);
            }
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        _media.Add(mediaResult.Value);
        UpdatedAt = now;

        if (Status == ProductStatus.Published)
        {
            RaiseProductChanged(now, timeProvider);
        }

        return mediaResult;
    }

    public Result RemoveMedia(ProductMediaId mediaId, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(mediaId);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status == ProductStatus.Submitted)
        {
            return ProductErrors.InvalidStateTransition;
        }

        ProductMedia? media = _media.FirstOrDefault(m => m.Id == mediaId);
        if (media is null)
        {
            return ProductErrors.MediaNotFound;
        }

        _media.Remove(media);
        DateTimeOffset now = timeProvider.GetUtcNow();
        UpdatedAt = now;

        if (Status == ProductStatus.Published)
        {
            RaiseProductChanged(now, timeProvider);
        }

        return Result.Success();
    }

    public Result Submit(Category category, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(category);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status is not (ProductStatus.Draft or ProductStatus.Rejected or ProductStatus.Unpublished))
        {
            return ProductErrors.InvalidStateTransition;
        }

        if (category.Id != CategoryId)
        {
            return ProductErrors.CategoryMismatch;
        }

        if (!category.IsActive)
        {
            return ProductErrors.CategoryInactive;
        }

        Dictionary<string, IReadOnlyList<string>> violations = CollectSubmissionViolations(category);
        if (violations.Count > 0)
        {
            return ProductErrors.SubmissionValidationFailed(violations);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Status = ProductStatus.Submitted;
        SubmittedAt = now;
        RejectionReason = null;
        UnpublishReason = null;
        UpdatedAt = now;

        RaiseDomainEvent(new ProductSubmittedDomainEvent(
            StronglyTypedId.NewGuid(timeProvider),
            now,
            Id,
            StoreId,
            CategoryId,
            Title));

        return Result.Success();
    }

    public Result Approve(Guid reviewerUserId, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (reviewerUserId == Guid.Empty)
        {
            return ProductErrors.ReviewerRequired;
        }

        if (Status != ProductStatus.Submitted)
        {
            return ProductErrors.InvalidStateTransition;
        }

        List<Variant> activeVariants = [.. _variants.Where(static v => v.IsActive)];
        if (activeVariants.Count == 0)
        {
            return ProductErrors.ActiveVariantRequired;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Status = ProductStatus.Published;
        PublishedAt = now;
        ReviewedByUserId = reviewerUserId;
        RejectionReason = null;
        UnpublishReason = null;
        UpdatedAt = now;

        IReadOnlyList<string> skus = [.. activeVariants.Select(static v => v.Sku)];
        IReadOnlyList<PublishedVariantSnapshot> variants =
        [
            .. activeVariants.Select(static v => new PublishedVariantSnapshot(v.Id, v.Sku, v.Title)),
        ];

        RaiseDomainEvent(new ProductPublishedDomainEvent(
            StronglyTypedId.NewGuid(timeProvider),
            now,
            Id,
            StoreId,
            CategoryId,
            Title,
            skus,
            variants));

        return Result.Success();
    }

    public Result Reject(Guid reviewerUserId, string? reason, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (reviewerUserId == Guid.Empty)
        {
            return ProductErrors.ReviewerRequired;
        }

        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > MaxReasonLength)
        {
            return ProductErrors.RejectionReasonRequired;
        }

        if (Status != ProductStatus.Submitted)
        {
            return ProductErrors.InvalidStateTransition;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        string trimmedReason = reason.Trim();
        Status = ProductStatus.Rejected;
        RejectedAt = now;
        ReviewedByUserId = reviewerUserId;
        RejectionReason = trimmedReason;
        UpdatedAt = now;

        RaiseDomainEvent(new ProductRejectedDomainEvent(
            StronglyTypedId.NewGuid(timeProvider),
            now,
            Id,
            StoreId,
            reviewerUserId,
            trimmedReason));

        return Result.Success();
    }

    public Result Unpublish(string? reason, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > MaxReasonLength)
        {
            return ProductErrors.UnpublishReasonRequired;
        }

        if (Status != ProductStatus.Published)
        {
            return ProductErrors.InvalidStateTransition;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        string trimmedReason = reason.Trim();
        Status = ProductStatus.Unpublished;
        UnpublishedAt = now;
        UnpublishReason = trimmedReason;
        UpdatedAt = now;

        IReadOnlyList<VariantId> variantIds = [.. _variants.Select(static v => v.Id)];
        RaiseDomainEvent(new ProductUnpublishedDomainEvent(
            StronglyTypedId.NewGuid(timeProvider),
            now,
            Id,
            StoreId,
            trimmedReason,
            variantIds));

        return Result.Success();
    }

    private Dictionary<string, IReadOnlyList<string>> CollectSubmissionViolations(Category category)
    {
        Dictionary<string, IReadOnlyList<string>> violations = new(StringComparer.Ordinal);

        if (string.IsNullOrWhiteSpace(Title.Ar))
        {
            violations["title.ar"] = ["Arabic product title is required for Egypt launch."];
        }

        if (string.IsNullOrWhiteSpace(Title.En))
        {
            violations["title.en"] = ["English product title is required for Egypt launch."];
        }

        if (!_variants.Any(static v => v.IsActive))
        {
            violations["variants"] = ["At least one active variant with a unique SKU is required."];
        }

        foreach ((string key, IReadOnlyList<string> errors) in category.AttributeTemplate.CollectViolations(_attributes))
        {
            violations[key] = errors;
        }

        return violations;
    }

    private void RaiseProductChanged(DateTimeOffset now, TimeProvider timeProvider)
    {
        RaiseDomainEvent(new ProductChangedDomainEvent(
            StronglyTypedId.NewGuid(timeProvider),
            now,
            Id,
            StoreId,
            CategoryId,
            Title,
            Slug));
    }

    private static Result<string> NormalizeSlug(string? slug)
    {
        if (string.IsNullOrWhiteSpace(slug))
        {
            return ProductErrors.SlugRequired;
        }

        string normalized = slug.Trim().ToLowerInvariant();
        if (normalized.Length > MaxSlugLength)
        {
            return ProductErrors.SlugRequired;
        }

        return SlugPattern().IsMatch(normalized)
            ? Result.Success(normalized)
            : ProductErrors.InvalidSlug;
    }

    private static Result<string?> NormalizeBrand(string? brand)
    {
        if (string.IsNullOrWhiteSpace(brand))
        {
            return Result.Success<string?>(null);
        }

        string trimmed = brand.Trim();
        return trimmed.Length > MaxBrandLength
            ? Result.Failure<string?>(ProductErrors.BrandTooLong)
            : Result.Success<string?>(trimmed);
    }

    [GeneratedRegex("^[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex SlugPattern();
}
