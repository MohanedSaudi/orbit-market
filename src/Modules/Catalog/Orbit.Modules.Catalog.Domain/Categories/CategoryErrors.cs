using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Catalog.Domain.Categories;

internal static class CategoryErrors
{
    public static readonly Error NameRequired = Error.Validation(
        "Catalog.Category.NameRequired",
        "Category Arabic and English names are both required.");

    public static readonly Error SlugRequired = Error.Validation(
        "Catalog.Category.SlugRequired",
        $"Category slug is required and cannot exceed {Category.MaxSlugLength} characters.");

    public static readonly Error InvalidSlug = Error.Validation(
        "Catalog.Category.InvalidSlug",
        "Category slug must contain only lowercase ASCII letters, digits, and hyphens.");

    public static readonly Error CannotBeOwnParent = Error.Validation(
        "Catalog.Category.CannotBeOwnParent",
        "A category cannot be its own parent.");

    public static readonly Error AttributeTemplateRequired = Error.Validation(
        "Catalog.Category.AttributeTemplateRequired",
        "Attribute template is required.");

    public static readonly Error AttributeKeyRequired = Error.Validation(
        "Catalog.Attribute.KeyRequired",
        $"Attribute key is required and cannot exceed {AttributeDefinition.MaxKeyLength} characters.");

    public static readonly Error InvalidAttributeKey = Error.Validation(
        "Catalog.Attribute.InvalidKey",
        "Attribute key must start with a lowercase letter and contain only lowercase letters, digits, underscores, or hyphens.");

    public static readonly Error AttributeLabelRequired = Error.Validation(
        "Catalog.Attribute.LabelRequired",
        "Attribute Arabic and English labels are both required.");

    public static readonly Error SelectAllowedValuesRequired = Error.Validation(
        "Catalog.Attribute.SelectAllowedValuesRequired",
        "Select attributes must define at least one allowed value.");

    public static readonly Error AlreadyInactive = Error.Conflict(
        "Catalog.Category.AlreadyInactive",
        "Category is already inactive.");

    public static readonly Error AlreadyActive = Error.Conflict(
        "Catalog.Category.AlreadyActive",
        "Category is already active.");

    public static Error DuplicateAttributeKey(string key) => Error.Validation(
        "Catalog.AttributeTemplate.DuplicateKey",
        $"Attribute key '{key}' is duplicated in the template.");

    public static Error InvalidAttributes(IReadOnlyDictionary<string, IReadOnlyList<string>> validationErrors) =>
        Error.Validation(
            "Catalog.Category.InvalidAttributes",
            "One or more product attributes failed category template validation.",
            validationErrors);
}
