namespace Orbit.Modules.Catalog.Contracts.Dtos;

public sealed record LocalizedTextDto(string Ar, string En);

public sealed record AttributeDefinitionDto(
    string Key,
    LocalizedTextDto Label,
    string DataType,
    bool IsRequired,
    IReadOnlyList<string> AllowedValues);

public sealed record AttributeTemplateDto(IReadOnlyList<AttributeDefinitionDto> Definitions);

public sealed record CategoryDto(
    Guid Id,
    LocalizedTextDto Name,
    string Slug,
    Guid? ParentId,
    bool IsActive,
    AttributeTemplateDto AttributeTemplate);
