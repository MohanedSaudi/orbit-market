using Orbit.Modules.Catalog.Contracts.Dtos;

namespace Orbit.Modules.Catalog.Application.Categories.GetCategoryTree;

internal sealed record CategoryTreeNodeDto(
    Guid Id,
    LocalizedTextDto Name,
    string Slug,
    Guid? ParentId,
    bool IsActive,
    AttributeTemplateDto AttributeTemplate,
    IReadOnlyList<CategoryTreeNodeDto> Children);

internal sealed record GetCategoryTreeResponse(IReadOnlyList<CategoryTreeNodeDto> Categories);
