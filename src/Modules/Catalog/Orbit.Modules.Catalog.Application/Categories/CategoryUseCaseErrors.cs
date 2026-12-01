using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Catalog.Application.Categories;

internal static class CategoryUseCaseErrors
{
    public static readonly Error CategoryNotFound = Error.NotFound(
        "Catalog.Category.NotFound",
        "Category was not found.");

    public static readonly Error ParentCategoryNotFound = Error.NotFound(
        "Catalog.Category.ParentNotFound",
        "Parent category was not found.");

    public static readonly Error SlugAlreadyExists = Error.Conflict(
        "Catalog.Category.SlugAlreadyExists",
        "A category with the specified slug already exists.");

    public static Error InvalidAttributeDataType(string? dataType) => Error.Validation(
        "Catalog.Attribute.InvalidDataType",
        $"Attribute data type '{dataType}' is not supported. Use Text, Number, Boolean, or Select.");
}
