using System.Text.RegularExpressions;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Domain.Categories.Events;
using Orbit.Modules.Catalog.Domain.Products;

namespace Orbit.Modules.Catalog.Domain.Categories;

internal sealed partial class Category : AggregateRoot<CategoryId>
{
    public const int MaxSlugLength = 120;

    private Category()
    {
        Name = LocalizedText.Empty;
        Slug = string.Empty;
        AttributeTemplate = AttributeTemplate.Empty;
    }

    private Category(
        CategoryId id,
        LocalizedText name,
        string slug,
        CategoryId? parentId,
        AttributeTemplate attributeTemplate,
        DateTimeOffset createdAt)
        : base(id)
    {
        Name = name;
        Slug = slug;
        ParentId = parentId;
        AttributeTemplate = attributeTemplate;
        IsActive = true;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    public LocalizedText Name { get; private set; }

    public string Slug { get; private set; }

    public CategoryId? ParentId { get; private set; }

    public AttributeTemplate AttributeTemplate { get; private set; }

    public bool IsActive { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Result<Category> Create(
        LocalizedText? name,
        string? slug,
        CategoryId? parentId,
        AttributeTemplate? attributeTemplate,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (name is null || !name.IsComplete)
        {
            return CategoryErrors.NameRequired;
        }

        Result<string> slugResult = NormalizeSlug(slug);
        if (slugResult.IsFailure)
        {
            return Result.Failure<Category>(slugResult.Error);
        }

        CategoryId id = CategoryId.New(timeProvider);
        if (parentId == id)
        {
            return CategoryErrors.CannotBeOwnParent;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Category category = new(
            id,
            name,
            slugResult.Value,
            parentId,
            attributeTemplate ?? AttributeTemplate.Empty,
            now);

        category.RaiseDomainEvent(new CategoryCreatedDomainEvent(
            StronglyTypedId.NewGuid(timeProvider),
            now,
            category.Id,
            category.Name,
            category.Slug,
            category.ParentId));

        return Result.Success(category);
    }

    public Result UpdateAttributeTemplate(AttributeTemplate? attributeTemplate, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (attributeTemplate is null)
        {
            return CategoryErrors.AttributeTemplateRequired;
        }

        AttributeTemplate = attributeTemplate;
        UpdatedAt = timeProvider.GetUtcNow();
        return Result.Success();
    }

    public Result Rename(LocalizedText? name, string? slug, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (name is null || !name.IsComplete)
        {
            return CategoryErrors.NameRequired;
        }

        Result<string> slugResult = NormalizeSlug(slug);
        if (slugResult.IsFailure)
        {
            return slugResult;
        }

        Name = name;
        Slug = slugResult.Value;
        UpdatedAt = timeProvider.GetUtcNow();
        return Result.Success();
    }

    public Result Deactivate(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (!IsActive)
        {
            return CategoryErrors.AlreadyInactive;
        }

        IsActive = false;
        UpdatedAt = timeProvider.GetUtcNow();
        return Result.Success();
    }

    public Result Activate(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (IsActive)
        {
            return CategoryErrors.AlreadyActive;
        }

        IsActive = true;
        UpdatedAt = timeProvider.GetUtcNow();
        return Result.Success();
    }

    private static Result<string> NormalizeSlug(string? slug)
    {
        if (string.IsNullOrWhiteSpace(slug))
        {
            return CategoryErrors.SlugRequired;
        }

        string normalized = slug.Trim().ToLowerInvariant();
        if (normalized.Length > MaxSlugLength)
        {
            return CategoryErrors.SlugRequired;
        }

        return SlugPattern().IsMatch(normalized)
            ? Result.Success(normalized)
            : CategoryErrors.InvalidSlug;
    }

    [GeneratedRegex("^[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex SlugPattern();
}
