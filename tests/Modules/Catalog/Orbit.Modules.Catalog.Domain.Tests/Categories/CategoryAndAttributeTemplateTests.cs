using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Domain.Categories;
using Orbit.Modules.Catalog.Domain.Categories.Events;
using Orbit.Modules.Catalog.Domain.Products;

namespace Orbit.Modules.Catalog.Domain.Tests.Categories;

public sealed class CategoryAndAttributeTemplateTests
{
    private static readonly DateTimeOffset InitialTime = new(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AttributeDefinition_ShouldRequireNonEmptyAllowedValues_WhenDataTypeIsSelect()
    {
        LocalizedText label = LocalizedText.Create("اللون", "Color").Value;

        Result<AttributeDefinition> emptySelect = AttributeDefinition.Create(
            "color",
            label,
            AttributeDataType.Select,
            isRequired: true,
            allowedValues: []);

        Assert.True(emptySelect.IsFailure);
        Assert.Equal(ErrorType.Validation, emptySelect.Error.Type);

        Result<AttributeDefinition> validSelect = AttributeDefinition.Create(
            " Color ",
            label,
            AttributeDataType.Select,
            isRequired: true,
            allowedValues: ["Black", "Black", " Silver "]);

        Assert.True(validSelect.IsSuccess);
        Assert.Equal("color", validSelect.Value.Key);
        Assert.Equal(["Black", "Silver"], validSelect.Value.AllowedValues);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData("123bad")]
    [InlineData("bad key!")]
    public void AttributeDefinition_ShouldRejectInvalidKeys(string? invalidKey)
    {
        LocalizedText label = LocalizedText.Create("الماركة", "Brand").Value;

        Result<AttributeDefinition> result = AttributeDefinition.Create(
            invalidKey,
            label,
            AttributeDataType.Text,
            isRequired: false);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
    }

    [Fact]
    public void AttributeDefinition_ShouldValidateBooleanAndNumberTypes()
    {
        AttributeDefinition is5G = AttributeDefinition.Create(
            "supports_5g",
            LocalizedText.Create("يدعم 5G", "Supports 5G").Value,
            AttributeDataType.Boolean,
            isRequired: true).Value;
        AttributeDefinition ram = AttributeDefinition.Create(
            "ram_gb",
            LocalizedText.Create("الذاكرة", "RAM").Value,
            AttributeDataType.Number,
            isRequired: true).Value;

        Assert.Null(is5G.ValidateValue("true"));
        Assert.NotNull(is5G.ValidateValue("yes"));
        Assert.Null(ram.ValidateValue("8"));
        Assert.NotNull(ram.ValidateValue("eight"));
    }

    [Fact]
    public void AttributeTemplate_ShouldRejectDuplicateKeysCaseInsensitively()
    {
        LocalizedText brandLabel = LocalizedText.Create("الماركة", "Brand").Value;
        AttributeDefinition first = AttributeDefinition.Create("brand", brandLabel, AttributeDataType.Text, true).Value;
        AttributeDefinition duplicate = AttributeDefinition.Create("BRAND", brandLabel, AttributeDataType.Text, false).Value;

        Result<AttributeTemplate> result = AttributeTemplate.Create([first, duplicate]);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
    }

    [Fact]
    public void AttributeTemplate_ValidateAttributes_ShouldReturnAllViolationsAtOnce()
    {
        AttributeDefinition brand = AttributeDefinition.Create(
            "brand",
            LocalizedText.Create("الماركة", "Brand").Value,
            AttributeDataType.Text,
            isRequired: true).Value;
        AttributeDefinition weight = AttributeDefinition.Create(
            "weight_grams",
            LocalizedText.Create("الوزن", "Weight").Value,
            AttributeDataType.Number,
            isRequired: true).Value;
        AttributeDefinition color = AttributeDefinition.Create(
            "color",
            LocalizedText.Create("اللون", "Color").Value,
            AttributeDataType.Select,
            isRequired: false,
            allowedValues: ["Black", "White"]).Value;

        AttributeTemplate template = AttributeTemplate.Create([brand, weight, color]).Value;

        Dictionary<string, string> supplied = new(StringComparer.Ordinal)
        {
            ["weight_grams"] = "not-a-number",
            ["color"] = "Purple",
        };

        Result validation = template.ValidateAttributes(supplied);

        Assert.True(validation.IsFailure);
        Assert.Equal(ErrorType.Validation, validation.Error.Type);
        Assert.Equal(3, validation.Error.ValidationErrors.Count);
        Assert.True(validation.Error.ValidationErrors.ContainsKey("attributes.brand"));
        Assert.True(validation.Error.ValidationErrors.ContainsKey("attributes.weight_grams"));
        Assert.True(validation.Error.ValidationErrors.ContainsKey("attributes.color"));
    }

    [Fact]
    public void AttributeTemplate_ShouldSupportStructuralEqualityAndEmptyTemplate()
    {
        AttributeDefinition brand1 = AttributeDefinition.Create(
            "brand",
            LocalizedText.Create("الماركة", "Brand").Value,
            AttributeDataType.Text,
            isRequired: true).Value;
        AttributeDefinition brand2 = AttributeDefinition.Create(
            "brand",
            LocalizedText.Create("الماركة", "Brand").Value,
            AttributeDataType.Text,
            isRequired: true).Value;

        AttributeTemplate t1 = AttributeTemplate.Create([brand1]).Value;
        AttributeTemplate t2 = AttributeTemplate.Create([brand2]).Value;

        Assert.Equal(t1, t2);
        Assert.Equal(t1.GetHashCode(), t2.GetHashCode());
        Assert.Same(AttributeTemplate.Empty, AttributeTemplate.Create(null).Value);
        Assert.True(AttributeTemplate.Empty.ValidateAttributes(null).IsSuccess);
    }

    [Fact]
    public void Category_Create_ShouldRaiseCategoryCreatedDomainEvent_AndEnforceLifecycleInvariants()
    {
        FakeTimeProvider timeProvider = new(InitialTime);
        LocalizedText name = LocalizedText.Create("إلكترونيات", "Electronics").Value;
        AttributeDefinition brand = AttributeDefinition.Create(
            "brand",
            LocalizedText.Create("الماركة", "Brand").Value,
            AttributeDataType.Text,
            isRequired: true).Value;
        AttributeTemplate initialTemplate = AttributeTemplate.Create([brand]).Value;

        Assert.True(Category.Create(null, "electronics", null, null, timeProvider).IsFailure);
        Assert.True(Category.Create(name, "bad slug!", null, null, timeProvider).IsFailure);

        Result<Category> created = Category.Create(name, "Electronics", parentId: null, initialTemplate, timeProvider);

        Assert.True(created.IsSuccess);
        Category category = created.Value;
        Assert.Equal("electronics", category.Slug);
        Assert.True(category.IsActive);
        CategoryCreatedDomainEvent createdEvent = Assert.Single(category.DomainEvents.OfType<CategoryCreatedDomainEvent>());
        Assert.Equal(category.Id, createdEvent.CategoryId);

        timeProvider.Advance(TimeSpan.FromMinutes(10));
        AttributeDefinition warranty = AttributeDefinition.Create(
            "warranty_months",
            LocalizedText.Create("الضمان", "Warranty").Value,
            AttributeDataType.Number,
            isRequired: false).Value;
        AttributeTemplate updatedTemplate = AttributeTemplate.Create([brand, warranty]).Value;

        Assert.True(category.UpdateAttributeTemplate(null, timeProvider).IsFailure);
        Result updateResult = category.UpdateAttributeTemplate(updatedTemplate, timeProvider);

        Assert.True(updateResult.IsSuccess);
        Assert.Equal(2, category.AttributeTemplate.Definitions.Count);
        Assert.Equal(timeProvider.GetUtcNow(), category.UpdatedAt);

        Assert.True(category.Rename(LocalizedText.Create("أجهزة", "Devices").Value, "devices", timeProvider).IsSuccess);
        Assert.Equal("devices", category.Slug);
        Assert.True(category.Rename(LocalizedText.CreateDraft("أجهزة", "").Value, "devices", timeProvider).IsFailure);

        Assert.True(category.Activate(timeProvider).IsFailure);
        Assert.True(category.Deactivate(timeProvider).IsSuccess);
        Assert.False(category.IsActive);
        Assert.True(category.Deactivate(timeProvider).IsFailure);
        Assert.True(category.Activate(timeProvider).IsSuccess);
        Assert.True(category.IsActive);
    }
}
