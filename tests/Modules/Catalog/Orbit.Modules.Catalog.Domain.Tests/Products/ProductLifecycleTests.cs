using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Domain.Categories;
using Orbit.Modules.Catalog.Domain.Products;
using Orbit.Modules.Catalog.Domain.Products.Events;

namespace Orbit.Modules.Catalog.Domain.Tests.Products;

public sealed class ProductLifecycleTests
{
    private static readonly DateTimeOffset InitialTime = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    private static Category CreateElectronicsCategory(FakeTimeProvider timeProvider)
    {
        AttributeDefinition brand = AttributeDefinition.Create(
            "brand",
            LocalizedText.Create("الماركة", "Brand").Value,
            AttributeDataType.Text,
            isRequired: true).Value;

        AttributeDefinition storage = AttributeDefinition.Create(
            "storage",
            LocalizedText.Create("السعة", "Storage").Value,
            AttributeDataType.Select,
            isRequired: true,
            allowedValues: ["128GB", "256GB"]).Value;

        AttributeTemplate template = AttributeTemplate.Create([brand, storage]).Value;
        return Category.Create(
            LocalizedText.Create("هواتف", "Phones").Value,
            "phones",
            parentId: null,
            template,
            timeProvider).Value;
    }

    [Fact]
    public void CreateDraft_ShouldValidateRequiredInputs()
    {
        FakeTimeProvider timeProvider = new(InitialTime);
        Category category = CreateElectronicsCategory(timeProvider);
        LocalizedText title = LocalizedText.Create("جالاكسي", "Galaxy").Value;

        Assert.True(Product.CreateDraft(Guid.Empty, category.Id, title, "galaxy", timeProvider).IsFailure);
        Assert.True(Product.CreateDraft(Guid.CreateVersion7(), null, title, "galaxy", timeProvider).IsFailure);
        Assert.True(Product.CreateDraft(Guid.CreateVersion7(), category.Id, null, "galaxy", timeProvider).IsFailure);
        Assert.True(Product.CreateDraft(Guid.CreateVersion7(), category.Id, title, "bad slug!", timeProvider).IsFailure);
        Assert.True(Product.CreateDraft(Guid.CreateVersion7(), category.Id, title, "galaxy", timeProvider, brand: new string('b', Product.MaxBrandLength + 1)).IsFailure);
    }

    [Fact]
    public void Submit_ShouldReturnAllViolationsWithoutTransitioningState_WhenTitlesAndMandatoryAttributesAreMissing()
    {
        FakeTimeProvider timeProvider = new(InitialTime);
        Category category = CreateElectronicsCategory(timeProvider);
        LocalizedText incompleteTitle = LocalizedText.CreateDraft("   ", "").Value;

        Product product = Product.CreateDraft(
            storeId: Guid.CreateVersion7(),
            categoryId: category.Id,
            title: incompleteTitle,
            slug: "galaxy-a56",
            timeProvider: timeProvider,
            attributes: new Dictionary<string, string>(StringComparer.Ordinal)).Value;

        Result submitResult = product.Submit(category, timeProvider);

        Assert.True(submitResult.IsFailure);
        Assert.Equal(ErrorType.Validation, submitResult.Error.Type);
        Assert.Equal(ProductStatus.Draft, product.Status);
        Assert.Null(product.SubmittedAt);
        Assert.Empty(product.DomainEvents);

        Assert.True(submitResult.Error.ValidationErrors.ContainsKey("title.ar"));
        Assert.True(submitResult.Error.ValidationErrors.ContainsKey("title.en"));
        Assert.True(submitResult.Error.ValidationErrors.ContainsKey("variants"));
        Assert.True(submitResult.Error.ValidationErrors.ContainsKey("attributes.brand"));
        Assert.True(submitResult.Error.ValidationErrors.ContainsKey("attributes.storage"));
    }

    [Fact]
    public void Submit_ShouldRejectCategoryMismatchAndInactiveCategory()
    {
        FakeTimeProvider timeProvider = new(InitialTime);
        Category category = CreateElectronicsCategory(timeProvider);
        Category otherCategory = Category.Create(
            LocalizedText.Create("أخرى", "Other").Value,
            "other",
            null,
            null,
            timeProvider).Value;

        Product product = Product.CreateDraft(
            Guid.CreateVersion7(),
            category.Id,
            LocalizedText.Create("جالاكسي", "Galaxy").Value,
            "galaxy",
            timeProvider).Value;

        Assert.Equal(ProductErrors.CategoryMismatch, product.Submit(otherCategory, timeProvider).Error);

        category.Deactivate(timeProvider);
        Assert.Equal(ProductErrors.CategoryInactive, product.Submit(category, timeProvider).Error);
    }

    [Fact]
    public void VariantAndMediaManagement_ShouldEnforceUniquenessAndPrimaryInvariants()
    {
        FakeTimeProvider timeProvider = new(InitialTime);
        Category category = CreateElectronicsCategory(timeProvider);

        Product product = Product.CreateDraft(
            Guid.CreateVersion7(),
            category.Id,
            LocalizedText.Create("جالاكسي", "Galaxy").Value,
            "galaxy-a56",
            timeProvider).Value;

        Result<Variant> first = product.AddVariant(
            "SKU-001",
            LocalizedText.Create("أسود 128", "Black 128GB").Value,
            new Dictionary<string, string>(StringComparer.Ordinal) { ["Color"] = "Black" },
            timeProvider);
        Result<Variant> second = product.AddVariant(
            "SKU-002",
            LocalizedText.Create("أبيض 128", "White 128GB").Value,
            null,
            timeProvider);
        Result<Variant> duplicate = product.AddVariant(
            "sku-001",
            LocalizedText.Create("رمادي 128", "Grey 128GB").Value,
            null,
            timeProvider);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.True(duplicate.IsFailure);
        Assert.Equal(ErrorType.Conflict, duplicate.Error.Type);
        Assert.Equal(2, product.Variants.Count);

        Result duplicateUpdate = product.UpdateVariant(
            second.Value.Id,
            "sku-001",
            LocalizedText.Create("محدث", "Updated").Value,
            null,
            timeProvider);
        Assert.Equal(ErrorType.Conflict, duplicateUpdate.Error.Type);

        Result validUpdate = product.UpdateVariant(
            second.Value.Id,
            "SKU-002-REV",
            LocalizedText.Create("أبيض محدث", "White Updated").Value,
            null,
            timeProvider);
        Assert.True(validUpdate.IsSuccess);
        Assert.Equal("SKU-002-REV", second.Value.Sku);

        second.Value.Deactivate(timeProvider);
        Assert.False(second.Value.IsActive);
        second.Value.Activate(timeProvider);
        Assert.True(second.Value.IsActive);

        Assert.True(product.RemoveVariant(second.Value.Id, timeProvider).IsSuccess);
        Assert.Equal(ProductErrors.VariantNotFound, product.RemoveVariant(VariantId.New(timeProvider), timeProvider).Error);

        Assert.True(product.AddMedia(" ", "image/webp", 0, true, timeProvider).IsFailure);
        Assert.True(product.AddMedia("key", " ", 0, true, timeProvider).IsFailure);
        Assert.True(product.AddMedia("key", "image/webp", -1, true, timeProvider).IsFailure);
        Assert.True(product.AddMedia("key", "image/webp", 0, true, timeProvider, new string('a', ProductMedia.MaxAltTextLength + 1)).IsFailure);

        Result<ProductMedia> media = product.AddMedia("catalog/a56-1.webp", "image/webp", 0, true, timeProvider, "Front view");
        Assert.True(media.IsSuccess);
        Assert.True(product.RemoveMedia(media.Value.Id, timeProvider).IsSuccess);
        Assert.Equal(ProductErrors.MediaNotFound, product.RemoveMedia(ProductMediaId.New(timeProvider), timeProvider).Error);
    }

    [Fact]
    public void Lifecycle_ShouldTransitionDraftToSubmittedToPublishedToUnpublished_AndRaiseDomainEvents()
    {
        FakeTimeProvider timeProvider = new(InitialTime);
        Category category = CreateElectronicsCategory(timeProvider);
        Guid storeId = Guid.CreateVersion7();
        Guid reviewerId = Guid.CreateVersion7();

        Product product = Product.CreateDraft(
            storeId,
            category.Id,
            LocalizedText.Create("جالاكسي A56", "Galaxy A56").Value,
            "galaxy-a56",
            timeProvider,
            LocalizedText.Create("وصف", "Description").Value,
            brand: "Samsung",
            attributes: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["brand"] = "Samsung",
                ["storage"] = "256GB",
            }).Value;

        Variant variant = product.AddVariant(
            "SAM-A56-256",
            LocalizedText.Create("256 جيجا", "256GB").Value,
            new Dictionary<string, string>(StringComparer.Ordinal) { ["color"] = "Black" },
            timeProvider).Value;

        Assert.True(product.AddMedia("catalog/a56-1.webp", "image/webp", 0, isPrimary: true, timeProvider).IsSuccess);
        Assert.True(product.AddMedia("catalog/a56-2.webp", "image/webp", 1, isPrimary: true, timeProvider).IsSuccess);
        Assert.Equal(1, product.Media.Count(m => m.IsPrimary));

        timeProvider.Advance(TimeSpan.FromMinutes(1));
        Assert.True(product.Submit(category, timeProvider).IsSuccess);
        Assert.Equal(ProductStatus.Submitted, product.Status);
        Assert.Single(product.DomainEvents.OfType<ProductSubmittedDomainEvent>());

        // Cannot mutate while submitted for moderation
        Assert.Equal(
            ProductErrors.InvalidStateTransition,
            product.UpdateDetails(category.Id, product.Title, product.Slug, null, null, null, timeProvider).Error);

        timeProvider.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(ProductErrors.ReviewerRequired, product.Approve(Guid.Empty, timeProvider).Error);
        Assert.True(product.Approve(reviewerId, timeProvider).IsSuccess);
        Assert.Equal(ProductStatus.Published, product.Status);
        ProductPublishedDomainEvent publishedEvent = Assert.Single(product.DomainEvents.OfType<ProductPublishedDomainEvent>());
        Assert.Equal(storeId, publishedEvent.StoreId);
        Assert.Single(publishedEvent.VariantSkus);

        // Published product cannot remove last active variant or blank out bilingual title
        Assert.Equal(ProductErrors.ActiveVariantRequired, product.RemoveVariant(variant.Id, timeProvider).Error);
        Assert.Equal(
            ProductErrors.CompleteTitleRequired,
            product.UpdateDetails(category.Id, LocalizedText.CreateDraft("جالاكسي", "").Value, product.Slug, null, null, null, timeProvider).Error);

        timeProvider.Advance(TimeSpan.FromMinutes(3));
        Assert.True(product.UpdateDetails(
            category.Id,
            LocalizedText.Create("جالاكسي A56 5G", "Galaxy A56 5G").Value,
            "galaxy-a56-5g",
            null,
            "Samsung",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["brand"] = "Samsung",
                ["storage"] = "256GB",
            },
            timeProvider).IsSuccess);
        Assert.Single(product.DomainEvents.OfType<ProductChangedDomainEvent>());

        timeProvider.Advance(TimeSpan.FromMinutes(4));
        Assert.Equal(ProductErrors.UnpublishReasonRequired, product.Unpublish(" ", timeProvider).Error);
        Assert.True(product.Unpublish("Vendor seasonal pause", timeProvider).IsSuccess);
        Assert.Equal(ProductStatus.Unpublished, product.Status);
        Assert.Single(product.DomainEvents.OfType<ProductUnpublishedDomainEvent>());

        Result invalidApprove = product.Approve(reviewerId, timeProvider);
        Assert.True(invalidApprove.IsFailure);
        Assert.Equal(ErrorType.Conflict, invalidApprove.Error.Type);
    }

    [Fact]
    public void Reject_ShouldTransitionSubmittedToRejectedAndAllowResubmission()
    {
        FakeTimeProvider timeProvider = new(InitialTime);
        Category category = CreateElectronicsCategory(timeProvider);
        Guid reviewerId = Guid.CreateVersion7();

        Product product = Product.CreateDraft(
            Guid.CreateVersion7(),
            category.Id,
            LocalizedText.Create("جالاكسي", "Galaxy").Value,
            "galaxy",
            timeProvider,
            attributes: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["brand"] = "Samsung",
                ["storage"] = "128GB",
            }).Value;
        product.AddVariant("SKU-1", LocalizedText.Create("افتراضي", "Default").Value, null, timeProvider);

        Assert.True(product.Submit(category, timeProvider).IsSuccess);
        Assert.Equal(ProductErrors.RejectionReasonRequired, product.Reject(reviewerId, " ", timeProvider).Error);
        Assert.True(product.Reject(reviewerId, "Blurry product image", timeProvider).IsSuccess);
        Assert.Equal(ProductStatus.Rejected, product.Status);
        Assert.Equal("Blurry product image", product.RejectionReason);
        Assert.Single(product.DomainEvents.OfType<ProductRejectedDomainEvent>());

        Assert.True(product.Submit(category, timeProvider).IsSuccess);
        Assert.Equal(ProductStatus.Submitted, product.Status);
        Assert.Null(product.RejectionReason);
    }
}
