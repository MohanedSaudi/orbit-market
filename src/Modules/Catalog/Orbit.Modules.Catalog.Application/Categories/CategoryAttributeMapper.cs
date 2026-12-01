using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Categories.CreateCategory;
using Orbit.Modules.Catalog.Contracts.Dtos;
using Orbit.Modules.Catalog.Domain.Categories;
using Orbit.Modules.Catalog.Domain.Products;

namespace Orbit.Modules.Catalog.Application.Categories;

internal static class CategoryAttributeMapper
{
    public static Result<AttributeTemplate> BuildTemplate(IReadOnlyList<AttributeDefinitionInput>? inputs)
    {
        if (inputs is null || inputs.Count == 0)
        {
            return Result.Success(AttributeTemplate.Empty);
        }

        List<AttributeDefinition> definitions = [];
        foreach (AttributeDefinitionInput input in inputs)
        {
            if (!Enum.TryParse<AttributeDataType>(input.DataType, ignoreCase: true, out AttributeDataType dataType) ||
                !Enum.IsDefined(dataType))
            {
                return Result.Failure<AttributeTemplate>(CategoryUseCaseErrors.InvalidAttributeDataType(input.DataType));
            }

            Result<LocalizedText> labelResult = LocalizedText.Create(input.LabelAr, input.LabelEn);
            if (labelResult.IsFailure)
            {
                return Result.Failure<AttributeTemplate>(labelResult.Error);
            }

            Result<AttributeDefinition> defResult = AttributeDefinition.Create(
                input.Key,
                labelResult.Value,
                dataType,
                input.IsRequired,
                input.AllowedValues);

            if (defResult.IsFailure)
            {
                return Result.Failure<AttributeTemplate>(defResult.Error);
            }

            definitions.Add(defResult.Value);
        }

        return AttributeTemplate.Create(definitions);
    }

    public static CategoryDto ToDto(Category category) =>
        new(
            category.Id.Value,
            new LocalizedTextDto(category.Name.Ar, category.Name.En),
            category.Slug,
            category.ParentId?.Value,
            category.IsActive,
            new AttributeTemplateDto(
            [
                .. category.AttributeTemplate.Definitions.Select(d => new AttributeDefinitionDto(
                    d.Key,
                    new LocalizedTextDto(d.Label.Ar, d.Label.En),
                    d.DataType.ToString(),
                    d.IsRequired,
                    [.. d.AllowedValues])),
            ]));
}
