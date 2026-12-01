namespace Orbit.Modules.Catalog.Presentation.Categories;

internal sealed record AttributeDefinitionRequest(
    string Key,
    string LabelAr,
    string LabelEn,
    string DataType,
    bool IsRequired,
    IReadOnlyList<string>? AllowedValues);

internal sealed record CreateCategoryRequest(
    string NameAr,
    string NameEn,
    string Slug,
    Guid? ParentId,
    IReadOnlyList<AttributeDefinitionRequest>? Attributes);
